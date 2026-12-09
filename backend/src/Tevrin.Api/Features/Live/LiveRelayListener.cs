using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Live;

namespace Tevrin.Api.Features.Live;

/// <summary>
/// FR-499 (1.0.0, M103): live updates across hosts. The consumer API commits project events (an app's run start, its gate
/// decisions) and sends <c>NOTIFY tevrin_live</c> with their ids (<see cref="LiveRelayMessages"/>). This host LISTENs on a
/// dedicated connection, reads those events by id and hands them to its <see cref="IProjectEventPublisher"/> (SignalR), as
/// if it had written them, so the owner's open pages update. The connection is re-opened after a failure (1 s, doubling up
/// to 30 s); events committed while it was down are only seen on the next refresh. No broker (§10 D1).
/// </summary>
public sealed partial class LiveRelayListener(
    IConfiguration configuration, IServiceScopeFactory scopes, IProjectEventPublisher publisher, ILogger<LiveRelayListener> logger) : BackgroundService
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    private readonly Channel<LiveRelayMessage> _received = Channel.CreateBounded<LiveRelayMessage>(
        new BoundedChannelOptions(1_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connectionString = configuration.GetConnectionString(DependencyInjection.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            LogNoDatabase(logger);
            return;
        }

        var relay = RelayAsync(stoppingToken);
        var backoff = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(stoppingToken);
                connection.Notification += (_, e) =>
                {
                    if (LiveRelayMessages.Parse(e.Payload) is { } message)
                    {
                        _received.Writer.TryWrite(message);
                    }
                };
                await using (var listen = new NpgsqlCommand($"LISTEN {LiveRelayMessages.Channel}", connection))
                {
                    await listen.ExecuteNonQueryAsync(stoppingToken);
                }

                LogListening(logger);
                backoff = TimeSpan.FromSeconds(1);
                while (!stoppingToken.IsCancellationRequested)
                {
                    await connection.WaitAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException or IOException)
            {
                LogReconnecting(logger, backoff, ex);
                try
                {
                    await Task.Delay(backoff, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
            }
        }

        _received.Writer.TryComplete();
        await relay;
    }

    /// <summary>Reads each received batch's events and publishes them (in order, one batch at a time).</summary>
    private async Task RelayAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in _received.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
                    var ids = message.EventIds.ToList();
                    var events = await db.Events.AsNoTracking()
                        .Where(e => ids.Contains(e.Id) && e.ProjectId == message.ProjectId)
                        .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id)
                        .ToListAsync(stoppingToken);
                    if (events.Count > 0)
                    {
                        await publisher.PublishAsync(events, stoppingToken);
                    }
                }
                catch (Exception ex) when (ex is NpgsqlException or DbUpdateException or InvalidOperationException or TimeoutException)
                {
                    LogRelayFailed(logger, message.ProjectId, ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Live relay: listening on tevrin_live.")]
    private static partial void LogListening(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: the listening connection failed; reconnecting in {Backoff}.")]
    private static partial void LogReconnecting(ILogger logger, TimeSpan backoff, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: events of project {ProjectId} couldn't be relayed.")]
    private static partial void LogRelayFailed(ILogger logger, Guid projectId, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live relay: no database connection string; not listening.")]
    private static partial void LogNoDatabase(ILogger logger);
}
