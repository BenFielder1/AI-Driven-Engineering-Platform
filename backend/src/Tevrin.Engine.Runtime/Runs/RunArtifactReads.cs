using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-509 (1.0.0): the reads behind declared inputs, shared with the official packs' inputs sources
/// (<c>PackInputsSource</c> in <c>Tevrin.Packs.Hosting</c>) so "current" and "pinned" mean one thing. Every version
/// returned passes its integrity check (FR-20: not corrupted, content matching its hash).
/// </summary>
public static class RunArtifactReads
{
    /// <summary>Whether <paramref name="artifact"/> passes its integrity check (FR-20).</summary>
    public static bool Intact(Artifact artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return ArtifactRules.IntegrityOf(artifact.Status, artifact.Content, artifact.ContentHash) == ArtifactIntegrity.Ok;
    }

    /// <summary>The run's current version of <paramref name="key"/>: its newest own version with no variant or map item
    /// index, not superseded, invalidated, rejected or corrupted, that is intact; or <c>null</c>.</summary>
    public static async Task<Artifact?> CurrentAsync(IEngineDbContext db, PipelineRun run, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(run);
        var versions = await db.Artifacts.AsNoTracking()
            .Where(AgentStageScope.InSubject(run))
            .Where(a => a.Type == key && a.Variant == null && a.ItemIndex == null
                && a.Status != ArtifactStatus.Superseded && a.Status != ArtifactStatus.Invalidated
                && a.Status != ArtifactStatus.Rejected && a.Status != ArtifactStatus.Corrupted)
            .OrderByDescending(a => a.Version)
            .ToListAsync(cancellationToken);
        return versions.FirstOrDefault(Intact);
    }

    /// <summary>The intact version of project-scope <paramref name="key"/> the run pinned at its start (FR-352), or <c>null</c>.</summary>
    public static async Task<Artifact?> PinnedAsync(IEngineDbContext db, PipelineRun run, string key, CancellationToken cancellationToken)
    {
        var pinned = await ProjectArtifacts.PinnedAsync(db, run, [key], cancellationToken);
        return pinned.FirstOrDefault(a => a.Type == key && Intact(a));
    }

    /// <summary>
    /// Every locked or superseded, intact version of <paramref name="key"/>, oldest first: the run's own plain versions, or
    /// the project's history for a project-scope artifact (<paramref name="projectScope"/>).
    /// </summary>
    public static async Task<IReadOnlyList<Artifact>> AllVersionsAsync(
        IEngineDbContext db, PipelineRun run, string key, bool projectScope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(run);
        var projectId = run.ProjectId;
        var query = projectScope
            ? db.Artifacts.AsNoTracking().Where(a => a.ProjectId == projectId && a.Scope == ArtifactScope.Project)
            : db.Artifacts.AsNoTracking().Where(AgentStageScope.InSubject(run)).Where(a => a.Variant == null && a.ItemIndex == null);
        var versions = await query
            .Where(a => a.Type == key && (a.Status == ArtifactStatus.Locked || a.Status == ArtifactStatus.Superseded))
            .OrderBy(a => a.Version)
            .ToListAsync(cancellationToken);
        return [.. versions.Where(Intact)];
    }

    /// <summary>The validator findings stored on the run's agent run <paramref name="agentRunId"/> (FR-350), or <c>null</c>.</summary>
    public static Task<string?> StoredFindingsAsync(IEngineDbContext db, Guid agentRunId, Guid runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.AgentRuns.AsNoTracking()
            .Where(r => r.Id == agentRunId && r.PipelineRunId == runId)
            .Select(r => r.ValidatorFindings)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>FR-395: the run's current declared scores, by metric then branch.</summary>
    public static async Task<IReadOnlyList<CurrentOutcome>> CurrentScoresAsync(IEngineDbContext db, Guid runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.OutcomeScores.AsNoTracking()
            .Where(s => s.PipelineRunId == runId && s.MetricDeclared && s.SupersededAt == null)
            .Select(s => new { s.Metric, s.Branch, s.Value, s.Score })
            .ToListAsync(cancellationToken);
        return [.. rows
            .OrderBy(r => r.Metric, StringComparer.Ordinal).ThenBy(r => r.Branch, StringComparer.Ordinal)
            .Select(r => new CurrentOutcome(r.Metric, r.Branch, r.Value, r.Score))];
    }
}
