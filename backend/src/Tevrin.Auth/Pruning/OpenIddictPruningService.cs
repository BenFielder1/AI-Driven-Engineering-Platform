using OpenIddict.Abstractions;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Auth.Pruning;

/// <summary>
/// FR-471, SPEC §8.1: once a day (from start-up, on the injected <see cref="TimeProvider"/>), OpenIddict's own pruning
/// removes the tokens and authorizations created more than 14 days ago that are no longer usable (expired, revoked or
/// redeemed). OpenIddict 8 drops its Quartz integration, so this hosted service calls <c>PruneAsync</c> itself. FR-537,
/// §4.125 (M109): the same pass deletes sign-in tickets created more than a day ago. A failed pass (the database
/// unreachable, a migration pending) is logged and retried the next day.
/// </summary>
public sealed partial class OpenIddictPruningService(IServiceScopeFactory scopes, TimeProvider time, ILogger<OpenIddictPruningService> logger)
    : BackgroundService
{
    /// <summary>Tokens and authorizations created before now minus this are pruned.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    /// <summary>How often a pass runs.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>The creation date before which entries are pruned at <paramref name="now"/>.</summary>
    public static DateTimeOffset Threshold(DateTimeOffset now) => now - Retention;

    /// <summary>§4.125: the creation date before which sign-in tickets are deleted at <paramref name="now"/> (a day).</summary>
    public static DateTimeOffset TicketThreshold(DateTimeOffset now) => now - SignInTicketRules.Retention;

    /// <summary>One pass: the counts of tokens, authorizations and sign-in tickets removed.</summary>
    public async Task<(long Tokens, long Authorizations, long Tickets)> RunOnceAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var threshold = Threshold(now);
        await using var scope = scopes.CreateAsyncScope();
        var tokens = await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(threshold, cancellationToken);
        var authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(threshold, cancellationToken);
        var tickets = await scope.ServiceProvider.GetRequiredService<SignInTicketStore>().PruneAsync(TicketThreshold(now), cancellationToken);
        LogPruned(logger, tokens, authorizations, threshold);
        LogTicketsPruned(logger, tickets);
        return (tokens, authorizations, tickets);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPruneFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pruned {Tokens} tokens and {Authorizations} authorizations created before {Threshold}")]
    private static partial void LogPruned(ILogger logger, long tokens, long authorizations, DateTimeOffset threshold);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pruned {Tickets} sign-in tickets older than a day")]
    private static partial void LogTicketsPruned(ILogger logger, long tickets);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OpenIddict pruning failed; the next pass runs in a day")]
    private static partial void LogPruneFailed(ILogger logger, Exception exception);
}
