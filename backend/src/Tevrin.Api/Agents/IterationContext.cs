using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Versions;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Artifacts;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Releases;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Specs;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;

namespace Tevrin.Api.Agents;

/// <summary>
/// What an agent job knows about the release version it works in (§4.10, §4.13, FR-70, FR-72): the version, whether it
/// has existing code (a base commit: a new version, an import, a scratch project on a repository with code), whether it
/// is an <b>iteration</b> (existing code or an earlier released/imported version), its <c>codebase_summary</c>, and the
/// previous released version's locked spec and project request (the <b>baseline inputs</b>, read-only). FR-123: the
/// composition's extra sections the spec must have (<see cref="StackSections"/>, set by the spec job).
/// </summary>
public sealed record IterationContext(
    ReleaseVersion? Version,
    bool HasExistingCode,
    bool IsIteration,
    Artifact? CodebaseSummary,
    Artifact? BaselineSpecification,
    Artifact? BaselineProjectRequest)
{
    public static IterationContext None { get; } = new(null, false, false, null, null, null);

    /// <summary>FR-123: the composition's required spec section titles (set by the spec job).</summary>
    public IReadOnlyList<string>? StackSections { get; init; }

    /// <summary>§4.13, FR-123: the spec validation context of this version, with the composition's extra sections.</summary>
    public SpecValidationContext SpecContext => SpecValidationContext.ForVersion(IsIteration, BaselineSpecification?.Content, StackSections);

    /// <summary>The input artifacts these contribute to a run (summary and baselines that exist).</summary>
    public IEnumerable<Artifact> Artifacts => new[] { CodebaseSummary, BaselineProjectRequest, BaselineSpecification }.OfType<Artifact>();
}

/// <summary>Reads the <see cref="IterationContext"/> of a project's current release version, and its analyst's state.</summary>
public sealed class IterationContextReader(TevrinDbContext db, AgentJobInputs inputs)
{
    public async Task<IterationContext> ReadAsync(Guid projectId, CancellationToken cancellationToken) =>
        await ReadAsync(projectId, await db.CurrentReleaseVersionIdAsync(projectId, cancellationToken), cancellationToken);

    /// <summary>FR-317: the <see cref="IterationContext"/> of release version <paramref name="releaseVersionId"/> (e.g. an
    /// engine run's subject); <see cref="IterationContext.None"/> without one.</summary>
    public async Task<IterationContext> ReadAsync(Guid projectId, Guid? releaseVersionId, CancellationToken cancellationToken)
    {
        if (releaseVersionId is not { } id)
        {
            return IterationContext.None;
        }

        var versions = await db.ReleaseVersions.AsNoTracking().Where(v => v.ProjectId == projectId).ToListAsync(cancellationToken);
        var version = versions.FirstOrDefault(v => v.Id == id);
        if (version is null)
        {
            return IterationContext.None;
        }

        // §4.10: the baseline is the highest released (or imported) version other than this one.
        var baseline = versions
            .Where(v => v.Id != id && ReleaseVersionRules.IsReleased(v.Status))
            .OrderByDescending(v => SemVer.TryParse(v.Version, out var parsed) ? parsed : null)
            .ThenByDescending(v => v.CreatedAt)
            .FirstOrDefault();
        var hasCode = !string.IsNullOrWhiteSpace(version.BaseCommitSha);
        // The version's highest locked intact summary (for the current version: AgentJobInputs.CurrentAsync).
        var summary = await LockedAsync(projectId, id, SdlcArtifacts.CodebaseSummary, cancellationToken);
        var baselineSpec = baseline is null ? null : await LockedAsync(projectId, baseline.Id, SdlcArtifacts.TechnicalSpecification, cancellationToken);
        var baselineRequest = baseline is null ? null : await LockedAsync(projectId, baseline.Id, SdlcArtifacts.ProjectRequest, cancellationToken);
        return new IterationContext(version, hasCode, hasCode || baseline is not null || version.BaseTag is not null, summary, baselineSpec, baselineRequest);
    }

    /// <summary>FR-70: where the version's latest <c>repository_analysis</c> job is.</summary>
    public async Task<AnalysisJobState> AnalysisStateAsync(Guid projectId, Guid releaseVersionId, CancellationToken cancellationToken) =>
        (await AnalysisJobAsync(projectId, releaseVersionId, cancellationToken)).State;

    /// <summary>FR-70: the version's latest <c>repository_analysis</c> job (id, or <c>null</c> when none) and its state.</summary>
    public async Task<(Guid? JobId, AnalysisJobState State)> AnalysisJobAsync(Guid projectId, Guid releaseVersionId, CancellationToken cancellationToken)
    {
        var jobs = await db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type == SdlcJobTypes.RepositoryAnalysis)
            .OrderByDescending(j => j.CreatedAt)
            .Select(j => new { j.Id, j.Status, j.Payload })
            .Take(20)
            .ToListAsync(cancellationToken);
        var job = jobs.FirstOrDefault(j => ReadVersionId(j.Payload) == releaseVersionId);
        var state = job?.Status switch
        {
            null => AnalysisJobState.None,
            JobStatus.Queued => AnalysisJobState.Queued,
            JobStatus.Running => AnalysisJobState.Running,
            JobStatus.Succeeded => AnalysisJobState.Succeeded,
            _ => AnalysisJobState.Failed,
        };
        return (job?.Id, state);
    }

    private async Task<Artifact?> LockedAsync(Guid projectId, Guid releaseVersionId, string type, CancellationToken cancellationToken)
    {
        var artifact = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.ProjectId == projectId && a.ReleaseVersionId == releaseVersionId && a.Type == type && a.Status == ArtifactStatus.Locked)
            .OrderByDescending(a => a.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return await inputs.IntactAsync(artifact, cancellationToken);
    }

    private static Guid? ReadVersionId(string payload)
    {
        try
        {
            return TevrinJson.Deserialize<RepositoryAnalysisJobPayload>(payload).ReleaseVersionId;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
