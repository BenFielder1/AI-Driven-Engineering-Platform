using OpenIddict.Abstractions;

namespace Tevrin.Auth.Pruning;

/// <summary>
/// FR-471, SPEC §8.1: once a day (from start-up, on the injected <see cref="TimeProvider"/>), OpenIddict's own pruning
/// removes the tokens and authorizations created more than 14 days ago that are no longer usable (expired, revoked or
/// redeemed). OpenIddict 8 drops its Quartz integration, so this hosted service calls <c>PruneAsync</c> itself. A failed
/// pass (the database unreachable, a migration pending) is logged and retried the next day.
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

    /// <summary>One pass: the counts of tokens and authorizations removed.</summary>
    public async Task<(long Tokens, long Authorizations)> RunOnceAsync(CancellationToken cancellationToken)
    {
        var threshold = Threshold(time.GetUtcNow());
        await using var scope = scopes.CreateAsyncScope();
        var tokens = await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(threshold, cancellationToken);
        var authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(threshold, cancellationToken);
        LogPruned(logger, tokens, authorizations, threshold);
        return (tokens, authorizations);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "OpenIddict pruning failed; the next pass runs in a day")]
    private static partial void LogPruneFailed(ILogger logger, Exception exception);
}
