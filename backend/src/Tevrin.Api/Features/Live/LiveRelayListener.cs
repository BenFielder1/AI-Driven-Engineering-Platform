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
/// if it had written them, so the owner's open pages update. The connection (unpooled, with keepalive, pinged after 30 s
/// without a notification) is re-opened after any failure (1 s, doubling up to 30 s), so the relay never stops the host; events committed while it was down are only seen on the next refresh. No broker (§10 D1).
/// <c>Live:Relay:Enabled=false</c> turns it off (the integration test hosts, which would each hold a connection); the
/// connection is closed when the host stops.
/// </summary>
public sealed partial class LiveRelayListener(
    IConfiguration configuration, IServiceScopeFactory scopes, IProjectEventPublisher publisher, ILogger<LiveRelayListener> logger) : BackgroundService
{
    /// <summary>The setting that turns the relay off (default on).</summary>
    public const string EnabledKey = "Live:Relay:Enabled";

    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>How long the listener waits for a notification before it pings its connection (also the TCP keepalive).</summary>
    private static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(30);

    private readonly Channel<LiveRelayMessage> _received = Channel.CreateBounded<LiveRelayMessage>(
        new BoundedChannelOptions(1_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue(EnabledKey, true))
        {
            LogDisabled(logger);
            return;
        }

        var connectionString = configuration.GetConnectionString(DependencyInjection.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            LogNoDatabase(logger);
            return;
        }

        // A dedicated, unpooled connection with TCP keepalive: a LISTEN must stay on one session, and a pooled connection
        // could be reset or handed out. The wait times out every IdleCheck and pings, so a half-open connection fails
        // (and is re-opened) instead of waiting forever.
        var listenConnection = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
            KeepAlive = (int)IdleCheck.TotalSeconds,
            TcpKeepAlive = true,
        };
        await using var dataSource = NpgsqlDataSource.Create(listenConnection.ConnectionString);
        var relay = RelayAsync(stoppingToken);
        var backoff = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await dataSource.OpenConnectionAsync(stoppingToken);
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
                    if (!await connection.WaitAsync(IdleCheck, stoppingToken))
                    {
                        await using var ping = new NpgsqlCommand("SELECT 1", connection);
                        await ping.ExecuteNonQueryAsync(stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Whatever failed, the relay only reconnects: it never stops this host.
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
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Live relay: turned off (Live:Relay:Enabled=false); not listening.")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live relay: no database connection string; not listening.")]
    private static partial void LogNoDatabase(ILogger logger);
}
