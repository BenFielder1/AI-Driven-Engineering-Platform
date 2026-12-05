using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Engine.Tests.Agents;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>
/// FR-509: <see cref="IDeclaredInputsStore"/> over <see cref="InMemoryAgentStageStore"/>, with the database store's rules
/// (<see cref="RunArtifactReads"/>): current is the newest plain own version that isn't superseded, invalidated, rejected
/// or corrupted and is intact; pinned is the version the run pinned; all is every locked or superseded version, oldest first.
/// </summary>
internal sealed class InMemoryDeclaredInputsStore(InMemoryAgentStageStore stages) : IDeclaredInputsStore
{
    public IAgentStageStore Stages => stages;

    public Task<Artifact?> CurrentAsync(PipelineRun run, string key, CancellationToken cancellationToken)
    {
        var inSubject = AgentStageScope.InSubject(run).Compile();
        return Task.FromResult(stages.Artifacts
            .Where(a => inSubject(a) && a.Type == key && a.Variant is null && a.ItemIndex is null
                && a.Status is not (ArtifactStatus.Superseded or ArtifactStatus.Invalidated or ArtifactStatus.Rejected or ArtifactStatus.Corrupted))
            .OrderByDescending(a => a.Version)
            .FirstOrDefault(RunArtifactReads.Intact));
    }

    public Task<Artifact?> PinnedAsync(PipelineRun run, string key, CancellationToken cancellationToken) =>
        Task.FromResult(run.PinnedArtifacts.TryGetValue(key, out var pin)
            ? stages.Artifacts.FirstOrDefault(a => a.Id == pin.ArtifactId && a.ProjectId == run.ProjectId && a.Scope == ArtifactScope.Project && RunArtifactReads.Intact(a))
            : null);

    public Task<IReadOnlyList<Artifact>> AllVersionsAsync(PipelineRun run, string key, bool projectScope, CancellationToken cancellationToken)
    {
        var inSubject = AgentStageScope.InSubject(run).Compile();
        return Task.FromResult<IReadOnlyList<Artifact>>([.. stages.Artifacts
            .Where(a => a.Type == key && a.Status is ArtifactStatus.Locked or ArtifactStatus.Superseded)
            .Where(a => projectScope
                ? a.ProjectId == run.ProjectId && a.Scope == ArtifactScope.Project
                : inSubject(a) && a.Variant is null && a.ItemIndex is null)
            .Where(RunArtifactReads.Intact)
            .OrderBy(a => a.Version)]);
    }

    public Task<string?> StoredFindingsAsync(PipelineRun run, Guid agentRunId, CancellationToken cancellationToken) =>
        Task.FromResult(stages.AgentRuns.FirstOrDefault(r => r.Id == agentRunId && r.PipelineRunId == run.Id)?.ValidatorFindings);

    public Task<IReadOnlyList<CurrentOutcome>> CurrentScoresAsync(PipelineRun run, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CurrentOutcome>>([.. stages.OutcomeScores
            .Where(s => s.PipelineRunId == run.Id && s.MetricDeclared && s.SupersededAt is null)
            .OrderBy(s => s.Metric, StringComparer.Ordinal).ThenBy(s => s.Branch, StringComparer.Ordinal)
            .Select(s => new CurrentOutcome(s.Metric, s.Branch, s.Value, s.Score))]);
}

/// <summary>Builds artifacts for the declared inputs tests.</summary>
internal static class InputArtifacts
{
    /// <summary>A run-scope version of <paramref name="key"/> owned by <paramref name="run"/> (no subject).</summary>
    public static Artifact Of(PipelineRun run, string key, int version, string content, ArtifactStatus status = ArtifactStatus.Locked, string? variant = null) => new()
    {
        ProjectId = run.ProjectId,
        PipelineRunId = run.Id,
        Type = key,
        Version = version,
        Content = content,
        ContentHash = ContentHash.Compute(content),
        Status = status,
        Variant = variant,
        CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(version),
    };

    /// <summary>A project-scope version of <paramref name="key"/> in <paramref name="run"/>'s project.</summary>
    public static Artifact Project(PipelineRun run, string key, int version, string content, ArtifactStatus status = ArtifactStatus.Locked) => new()
    {
        ProjectId = run.ProjectId,
        Scope = ArtifactScope.Project,
        Type = key,
        Version = version,
        Content = content,
        ContentHash = ContentHash.Compute(content),
        Status = status,
        CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(version),
    };
}
