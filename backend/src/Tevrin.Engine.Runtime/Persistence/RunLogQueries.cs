using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Outcomes;

namespace Tevrin.Engine.Runtime.Persistence;

/// <summary>
/// FR-297, FR-298: read-only queries over the run log. Aggregation runs in the database; the averages come from
/// <see cref="RunLogStats"/>. Which projects a user may see is the caller's filter (pass the visible project ids).
/// </summary>
public sealed class RunLogQueries(IEngineDbContext db)
{
    /// <summary>FR-297: the cost (sum of <c>cost_estimate</c>, runs of unknown cost left out) and token totals of the agent
    /// runs linked to <paramref name="pipelineRunId"/>; zero when it has none. FR-605: also the cached and written input
    /// tokens and how many runs' cost is unknown.</summary>
    public async Task<RunTotals> RunTotalsAsync(Guid pipelineRunId, CancellationToken cancellationToken)
    {
        var totals = await db.AgentRuns.AsNoTracking()
            .Where(r => r.PipelineRunId == pipelineRunId)
            .GroupBy(r => 1)
            .Select(g => new
            {
                Runs = g.Count(),
                Cost = g.Sum(r => r.CostEstimate) ?? 0m,
                Input = g.Sum(r => (long)r.InputTokens),
                Output = g.Sum(r => (long)r.OutputTokens),
                Cached = g.Sum(r => (long?)r.CachedInputTokens) ?? 0L,
                Written = g.Sum(r => (long?)r.CacheWriteTokens) ?? 0L,
                Unpriced = g.Count(r => r.CostEstimate == null),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return totals is null
            ? RunTotals.None
            : new RunTotals(totals.Runs, totals.Cost, totals.Input, totals.Output)
            {
                CachedInputTokens = totals.Cached,
                CacheWriteTokens = totals.Written,
                CostUnknownRuns = totals.Unpriced,
            };
    }

    /// <summary>
    /// FR-298: the agent runs of <paramref name="pipelineId"/>'s runs in <paramref name="projectIds"/> (the projects the caller
    /// may see; none gives none) grouped by agent key and prompt version, with counts, average tokens, cost, latency and
    /// duration and the failure rate. Sorted by agent key, then prompt version.
    /// </summary>
    public Task<IReadOnlyList<PromptStats>> PromptStatsAsync(
        string pipelineId, IReadOnlyCollection<Guid> projectIds, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(pipelineId);
        ArgumentNullException.ThrowIfNull(projectIds);
        if (projectIds.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<PromptStats>>([]);
        }

        var ids = projectIds.ToArray();
        return PromptStatsAsync(
            db.PipelineRuns.AsNoTracking().Where(p => p.PipelineId == pipelineId && ids.Contains(p.ProjectId)),
            cancellationToken);
    }

    /// <summary>FR-298: <see cref="PromptStatsAsync(string, IReadOnlyCollection{Guid}, CancellationToken)"/> over the
    /// projects in <paramref name="visibleProjectIds"/>, a query composed into the aggregation as a subquery (§8: filtered
    /// in SQL; an empty query gives nothing).</summary>
    public Task<IReadOnlyList<PromptStats>> PromptStatsForVisibleProjectsAsync(
        string pipelineId, IQueryable<Guid> visibleProjectIds, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(pipelineId);
        ArgumentNullException.ThrowIfNull(visibleProjectIds);
        return PromptStatsAsync(
            db.PipelineRuns.AsNoTracking().Where(p => p.PipelineId == pipelineId && visibleProjectIds.Contains(p.ProjectId)),
            cancellationToken);
    }

    /// <summary>FR-298: <see cref="PromptStatsAsync(string, IReadOnlyCollection{Guid}, CancellationToken)"/> over every
    /// project. For administrators only: the caller must have checked that.</summary>
    public Task<IReadOnlyList<PromptStats>> PromptStatsForAllProjectsAsync(string pipelineId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(pipelineId);
        return PromptStatsAsync(db.PipelineRuns.AsNoTracking().Where(p => p.PipelineId == pipelineId), cancellationToken);
    }

    private async Task<IReadOnlyList<PromptStats>> PromptStatsAsync(IQueryable<PipelineRun> runs, CancellationToken cancellationToken)
    {
        var groups = await GroupsQuery(runs).ToListAsync(cancellationToken);
        var stats = RunLogStats.Summarise(groups.Select(g => new PromptRunSums(
            g.Agent, g.PromptVersion, g.Runs, g.Finished, g.Failed, g.Input, g.Output, g.Cost, g.LatencyRuns, g.Latency, g.Duration)
        {
            CostUnknownRuns = g.CostUnknown,
        }));
        var means = OutcomeScoring.Means(await OutcomeScoresAsync(runs, cancellationToken))
            .ToLookup(m => (m.Agent, m.PromptVersion));
        return [.. stats.Select(s => means.Contains((s.Agent, s.PromptVersion))
            ? s with { Outcomes = [.. means[(s.Agent, s.PromptVersion)]] }
            : s)];
    }

    /// <summary>
    /// FR-353: the outcome scores of <paramref name="runs"/>, each attributed to the agent run it rates: an agent-run
    /// target directly, an artifact target through the agent run that produced the artifact (artifacts with no producing
    /// agent run, such as inputs, aren't attributed). Filtered and joined in SQL.
    /// </summary>
    private async Task<IReadOnlyList<AttributedOutcomeScore>> OutcomeScoresAsync(IQueryable<PipelineRun> runs, CancellationToken cancellationToken)
    {
        var runIds = runs.Select(p => p.Id);
        // FR-374, §4.83: only current scores; a superseded declared score is a correction's mistake.
        var scores = db.OutcomeScores.AsNoTracking().Where(s => runIds.Contains(s.PipelineRunId) && s.SupersededAt == null);
        var direct = await scores.Where(s => s.AgentRunId != null)
            .Join(db.AgentRuns.AsNoTracking(), s => s.AgentRunId, r => (Guid?)r.Id, (s, r) => new { r.Agent, r.PromptVersion, s.Metric, Target = r.Id, s.Score })
            .ToListAsync(cancellationToken);
        var viaArtifact = await scores.Where(s => s.ArtifactId != null)
            .Join(db.Artifacts.AsNoTracking(), s => s.ArtifactId, a => (Guid?)a.Id, (s, a) => new { s.Metric, s.Score, Target = a.Id, a.AgentRunId })
            .Join(db.AgentRuns.AsNoTracking(), x => x.AgentRunId, r => (Guid?)r.Id, (x, r) => new { r.Agent, r.PromptVersion, x.Metric, x.Target, x.Score })
            .ToListAsync(cancellationToken);
        return [.. direct.Concat(viaArtifact).Select(x => new AttributedOutcomeScore(x.Agent, x.PromptVersion, x.Metric, x.Target.ToString("N"), x.Score))];
    }

    /// <summary>
    /// The per-(agent, prompt version) sums. A failure is a <c>failed</c> run or a <c>succeeded</c> run whose output
    /// validation rejected (<see cref="StageValidationRules.RejectedErrorPrefix"/>, D-0.7.0-33).
    /// </summary>
    internal IQueryable<PromptGroupRow> GroupsQuery(IQueryable<PipelineRun> runs) =>
        db.AgentRuns.AsNoTracking()
            .Join(runs, r => r.PipelineRunId, p => (Guid?)p.Id, (r, p) => r)
            .GroupBy(r => new { r.Agent, r.PromptVersion })
            .Select(g => new PromptGroupRow
            {
                Agent = g.Key.Agent,
                PromptVersion = g.Key.PromptVersion,
                Runs = g.Count(),
                Finished = g.Count(r => r.Status == AgentRunStatus.Succeeded || r.Status == AgentRunStatus.Failed),
                Failed = g.Count(r => r.Status == AgentRunStatus.Failed
                    || (r.Status == AgentRunStatus.Succeeded && r.Error != null && r.Error.StartsWith(StageValidationRules.RejectedErrorPrefix))),
                Input = g.Sum(r => (long)r.InputTokens),
                Output = g.Sum(r => (long)r.OutputTokens),
                Cost = g.Sum(r => r.CostEstimate) ?? 0m,
                CostUnknown = g.Count(r => r.CostEstimate == null),
                LatencyRuns = g.Count(r => r.LatencyMs != null),
                Latency = g.Sum(r => r.LatencyMs ?? 0),
                Duration = g.Sum(r => r.DurationMs),
            });
}

/// <summary>One row of <see cref="RunLogQueries.GroupsQuery"/>.</summary>
internal sealed class PromptGroupRow
{
    public string Agent { get; init; } = string.Empty;

    public string PromptVersion { get; init; } = string.Empty;

    public int Runs { get; init; }

    public int Finished { get; init; }

    public int Failed { get; init; }

    public long Input { get; init; }

    public long Output { get; init; }

    public decimal Cost { get; init; }

    public int CostUnknown { get; init; }

    public int LatencyRuns { get; init; }

    public long Latency { get; init; }

    public long Duration { get; init; }
}
