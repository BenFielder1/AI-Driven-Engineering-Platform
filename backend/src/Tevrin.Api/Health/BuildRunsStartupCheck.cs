using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Tevrin.Api.Auth;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Health;

/// <summary>FR-615: what the start-up check found: Build projects with no pipeline run for their current version.</summary>
public sealed class BuildRunsReport
{
    private volatile Result? _result;

    /// <summary>The last result, or <c>null</c> before the check has run (or when it couldn't).</summary>
    public Result? Last => _result;

    public void Record(int count, IReadOnlyList<Guid> ids) => _result = new Result(count, ids);

    public sealed record Result(int Count, IReadOnlyList<Guid> Ids);
}

/// <summary>
/// FR-615: once at start-up, when the schema is up to date, logs a warning listing the ids of every Build project with no
/// pipeline run for its current release version (FR-614 made the run the only state; such a project can't move). Runs in
/// the background, so start-up never waits on the database; skipped while the build writes the contract.
/// </summary>
public sealed partial class BuildRunsStartupCheck(IServiceScopeFactory scopes, BuildRunsReport report, ILogger<BuildRunsStartupCheck> logger)
    : BackgroundService
{
    /// <summary>The most ids listed in the warning and the health check.</summary>
    public const int ListedIds = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (WebSignInRules.IsBuildTimeGeneration)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            if ((await db.Database.GetPendingMigrationsAsync(stoppingToken)).Any())
            {
                LogSkipped(logger);
                return;
            }

            var (count, ids) = await BuildRuns.WithoutRunAsync(db, ListedIds, stoppingToken);
            report.Record(count, ids);
            if (count > 0)
            {
                LogWithoutRun(logger, count, string.Join(", ", ids));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSkipped(logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "{Count} Build project(s) have no pipeline run for their current version and can't move (FR-615): {ProjectIds}")]
    private static partial void LogWithoutRun(ILogger logger, int count, string projectIds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Build projects not checked for pipeline runs at start-up: the database isn't ready")]
    private static partial void LogSkipped(ILogger logger);
}

/// <summary>
/// FR-615: readiness reports <c>build-runs</c> as degraded (still HTTP 200, so a deploy isn't blocked) when the start-up
/// check found Build projects with no pipeline run, with their count only (the endpoint is public; the ids are logged);
/// healthy otherwise, or before the check has run.
/// </summary>
public sealed class BuildRunsHealthCheck(BuildRunsReport report) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(report.Last is { Count: > 0 } found
            ? HealthCheckResult.Degraded($"{found.Count} Build project(s) have no pipeline run; their ids are in the start-up log.")
            : HealthCheckResult.Healthy(report.Last is null ? "Not checked yet." : "Every Build project has a pipeline run."));
}
