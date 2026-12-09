using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Live;

namespace Tevrin.Platform.Live;

/// <summary>
/// FR-499 (1.0.0, M103): the project event publisher of a host without SignalR (the consumer API). After a transaction with
/// project events commits, it sends <c>NOTIFY tevrin_live</c> with their ids only (<see cref="LiveRelayMessages"/>, each
/// payload under 1 KB); <c>api</c> listens and relays them to its SignalR groups. Never throws: a lost notification only
/// delays a live view until its next refresh.
/// </summary>
public sealed partial class PostgresLiveNotifier(IConfiguration configuration, ILogger<PostgresLiveNotifier> logger) : IProjectEventPublisher
{
    public async Task PublishAsync(IReadOnlyList<AuditEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        var payloads = events
            .Where(e => e.ProjectId is not null)
            .GroupBy(e => e.ProjectId!.Value)
            .SelectMany(g => LiveRelayMessages.Format(g.Key, [.. g.Select(e => e.Id)]))
            .ToList();
        if (payloads.Count == 0)
        {
            return;
        }

        try
        {
            await using var connection = new NpgsqlConnection(configuration.GetConnectionString(DependencyInjection.ConnectionStringName));
            await connection.OpenAsync(cancellationToken);
            foreach (var payload in payloads)
            {
                await using var command = new NpgsqlCommand("SELECT pg_notify(@channel, @payload)", connection);
                command.Parameters.AddWithValue("channel", LiveRelayMessages.Channel);
                command.Parameters.AddWithValue("payload", payload);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            LogNotifyFailed(logger, payloads.Count, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live relay: {Count} notification(s) couldn't be sent; live views refresh later.")]
    private static partial void LogNotifyFailed(ILogger logger, int count, Exception exception);
}
