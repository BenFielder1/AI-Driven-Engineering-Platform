using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Artifacts;

/// <summary>FR-181–FR-186: the stack profile half of <see cref="ArtifactService"/>: checking an edited profile, preparing its
/// approval and pinning the approved composition.</summary>
public sealed partial class ArtifactService
{
    /// <summary>
    /// FR-183: an edited <c>stack_profile</c>'s content, checked and re-rendered: <c>VALIDATION</c> (details <c>"field: message"</c>)
    /// for an unreadable block, options outside the catalog, FR-119 paths, layer paths that aren't folders and cited files
    /// that don't exist at the base commit (when it can be read), or a VCS other than the repository's host.
    /// </summary>
    private async Task<Result<string>> NormaliseProfileAsync(Project project, string content, CancellationToken cancellationToken)
    {
        var parsed = StackProfile.Parse(content);
        if (parsed.IsFailure)
        {
            return Result.Failure<string>(parsed.Error!);
        }

        var version = project.CurrentReleaseVersionId is { } versionId
            ? await db.ReleaseVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, cancellationToken)
            : null;
        if (version is null)
        {
            return Result.Failure<string>(new DomainError(ErrorCodes.WrongPhase, "No version is in development."));
        }

        var repoBase = await profileBases.ReadAsync(version, detect: false, cancellationToken);
        var checkedProfile = StackProfile.Check(parsed.Value.Document, new StackProfileContext(catalogs.Current, repoBase.RepoVcs, repoBase.Files));
        if (checkedProfile.IsFailure)
        {
            return Result.Failure<string>(checkedProfile.Error!);
        }

        // FR-645: the recommendation is the server's record beside the layers; an edit keeps it, whatever the client sent.
        var document = StackProfile.Reconcile(parsed.Value.Document, null, repoBase.RepoVcs, version.BaseCommitSha) with
        {
            Recommendation = await RecommendationAsync(version, cancellationToken),
        };
        return Result.Success(StackProfile.Render(parsed.Value.Narrative, document));
    }

    /// <summary>The recommendation in the newest readable profile of <paramref name="version"/>, or <c>null</c> for one that didn't ask for it.</summary>
    private async Task<StackProfileRecommendation?> RecommendationAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        if (version.StackSource != StackSource.Recommend)
        {
            return null;
        }

        var contents = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.ProjectId == version.ProjectId && a.ReleaseVersionId == version.Id && a.Type == SdlcArtifacts.StackProfile && a.Status != ArtifactStatus.Corrupted)
            .OrderByDescending(a => a.Version)
            .Select(a => a.Content)
            .Take(5)
            .ToListAsync(cancellationToken);
        return contents.Select(StackProfile.Parse).Where(p => p.IsSuccess).Select(p => p.Value.Document.Recommendation).FirstOrDefault(r => r is not null);
    }

    /// <summary>
    /// FR-181, FR-183, §4.27 "Approval": only in <c>analysis</c> (<c>WRONG_PHASE</c>); the profile must read, every layer be
    /// resolved (<c>STACK_PROFILE_INCOMPLETE</c>), and its layers and hosts pass the <c>PUT /stack</c> rules
    /// (<c>STACK_INCOMPATIBLE</c>, <c>VCS_MISMATCH</c>, <c>VALIDATION</c>). With <paramref name="generalist"/> on a draft that
    /// doesn't choose it yet, the choice is recorded on a new version authored by the approver (the draft is superseded;
    /// rule 9), which is the one locked. Returns the version to lock and the approval.
    /// </summary>
    private async Task<Result<(Artifact Artifact, StackProfileApproval Approval)>> PrepareProfileApprovalAsync(
        Project project, Artifact draft, List<Artifact> artifacts, bool generalist, Guid userId, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var build = await db.StateAsync(project, cancellationToken);
        if (build.Phase != Phase.Analysis)
        {
            return Result.Failure<(Artifact, StackProfileApproval)>(new DomainError(
                ErrorCodes.WrongPhase, $"The stack profile is approved during analysis; the project is in {build.Phase.ToWire()}. Change the stack in Settings → Stack instead."));
        }

        var parsed = StackProfile.Parse(draft.Content);
        if (parsed.IsFailure)
        {
            return Result.Failure<(Artifact, StackProfileApproval)>(parsed.Error!);
        }

        var document = parsed.Value.Document;
        var approval = StackProfile.Approve(
            generalist ? document with { Generalist = true } : document,
            catalogs.Current,
            await projectStacks.RepoHostAsync(project.Id, cancellationToken));
        if (approval.IsFailure)
        {
            return Result.Failure<(Artifact, StackProfileApproval)>(approval.Error!);
        }

        if (!generalist || document.Generalist)
        {
            return Result.Success((draft, approval.Value));
        }

        var existing = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.ProjectId == project.Id && a.Type == SdlcArtifacts.StackProfile)
            .Select(a => new ArtifactVersion(a.Version, a.Status))
            .ToListAsync(cancellationToken);
        var numbering = ArtifactRules.NewDraft(existing);
        var content = StackProfile.Render(parsed.Value.Narrative, document with { Generalist = true });
        var recorded = new Artifact
        {
            ProjectId = project.Id,
            Type = SdlcArtifacts.StackProfile,
            Version = numbering.Version,
            ParentVersion = numbering.ParentVersion,
            Content = content,
            ContentHash = ContentHash.Compute(content),
            Status = ArtifactStatus.Draft,
            CheckpointAtCreation = build.Checkpoint,
            ReleaseVersionId = draft.ReleaseVersionId,
            CreatedByUserId = userId,
            CreatedAt = now,
        };
        draft.Status = ArtifactStatus.Superseded;
        db.Artifacts.Add(recorded);
        artifacts.Add(recorded);
        db.AddEvent(
            EventTypes.ArtifactSuperseded,
            project.Id,
            new { artifactId = draft.Id, type = draft.Type, version = draft.Version, supersededByVersion = recorded.Version },
            actor,
            now);
        db.AddEvent(
            EventTypes.ArtifactCreated,
            project.Id,
            new { artifactId = recorded.Id, type = recorded.Type, version = recorded.Version, parentVersion = recorded.ParentVersion, author = "user" },
            actor,
            now);
        return Result.Success((recorded, approval.Value));
    }

    /// <summary>
    /// FR-183, FR-186: pins the approved profile's composition (or none, for No stack) on the version with its catalog version
    /// and hash, sets <c>stack_packs</c>, and records <c>STACK_PROFILE_APPROVED</c>. A composition that differs from the stack
    /// the version's code was built with (the one pinned before, else the base version's) is a stack change (FR-117,
    /// <c>STACK_CHANGED</c> with the changed layers). Saved with the approval, in one transaction.
    /// </summary>
    private async Task PinProfileAsync(Project project, ReleaseVersion version, Artifact artifact, StackProfileApproval approval, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var from = StackCompositionJson.Deserialize(version.StackComposition) ?? await BaseCompositionAsync(version, cancellationToken);
        var to = approval.Composition;
        ProjectStackService.Pin(version, to);
        projectStacks.SyncPacks(project, to);
        IReadOnlyList<string> layersChanged = from is null || to is null ? [] : StackPinning.LayersChanged(from, to);
        if (from is not null && to is not null && layersChanged.Count > 0)
        {
            db.AddEvent(
                EventTypes.StackChanged,
                project.Id,
                new
                {
                    releaseVersionId = version.Id,
                    version = version.Version,
                    from,
                    to,
                    layersChanged,
                    catalogVersion = to.CatalogVersion,
                    catalogHash = to.CatalogHash,
                    fromPresetId = (string?)null,
                },
                actor,
                now);
        }

        db.AddEvent(
            EventTypes.StackProfileApproved,
            project.Id,
            new
            {
                artifactId = artifact.Id,
                version = artifact.Version,
                releaseVersionId = version.Id,
                generalist = approval.Generalist,
                catalogVersion = to?.CatalogVersion,
                catalogHash = to?.CatalogHash,
                stackPacks = project.StackPacks,
                layersChanged,
            },
            actor,
            now);
    }

    /// <summary>FR-186: the composition of the released (or imported) version this one builds on (same commit), or <c>null</c>.</summary>
    private async Task<StackComposition?> BaseCompositionAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(version.BaseCommitSha))
        {
            return null;
        }

        var json = await db.ReleaseVersions.AsNoTracking()
            .Where(v => v.ProjectId == version.ProjectId && v.Id != version.Id && v.MergeCommitSha == version.BaseCommitSha)
            .Where(v => v.Status == ReleaseVersionStatus.Released || v.Status == ReleaseVersionStatus.Imported)
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => v.StackComposition)
            .FirstOrDefaultAsync(cancellationToken);
        return StackCompositionJson.Deserialize(json);
    }
}
