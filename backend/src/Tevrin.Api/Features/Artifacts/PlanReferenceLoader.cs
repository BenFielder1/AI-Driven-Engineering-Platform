using Tevrin.Api.Agents;
using Tevrin.Api.Features.Stack;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure.Git;

namespace Tevrin.Api.Features.Artifacts;

/// <summary>
/// FR-635: what the fields of a new implementation plan are checked against: the current specification's headings, and the
/// files of the version's base commit together with those already on its branch (a plan can be replaced half-way).
/// </summary>
public sealed partial class PlanReferenceLoader(AgentJobInputs inputs, VersionStackLoader stacks, IWorkingCopies workingCopies, ILogger<PlanReferenceLoader> logger)
{
    /// <summary>
    /// The agents and rules for a plan of <paramref name="type"/> an Owner is editing; <paramref name="latest"/> is the content
    /// of its latest version. Only an implementation plan gets references; without them the fields aren't checked.
    /// </summary>
    public async Task<PlanAgents> ForEditAsync(Guid projectId, string type, VersionStackContext version, string? latest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        var agents = version.PlanAgents(type);
        return type == SdlcArtifacts.ImplementationPlan
            ? agents with
            {
                References = await LoadAsync(projectId, version, cancellationToken) with
                {
                    EditedByOwner = true,
                    EarlierPlanUsedFields = latest is not null && PlanStepFields.AreUsed(PlanDocument.ReadSteps(latest)),
                },
            }
            : agents;
    }

    /// <summary>The references of a plan an agent has just generated.</summary>
    public async Task<PlanReferences> LoadAsync(Guid projectId, VersionStackContext version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        var spec = await inputs.CurrentAsync(projectId, SdlcArtifacts.TechnicalSpecification, cancellationToken);
        return new PlanReferences(
            spec is null ? null : SpecificationIndex.Parse(spec.Content),
            await RepoFilesAsync(projectId, version, cancellationToken));
    }

    /// <summary>The files, or <c>null</c> when the base commit's aren't known: then <c>read</c> isn't checked for existence.</summary>
    private async Task<IReadOnlySet<string>?> RepoFilesAsync(Guid projectId, VersionStackContext version, CancellationToken cancellationToken)
    {
        // Not version.BaseFiles: that ignores case, and a version without a composition doesn't have it.
        if (version.Version is not { } release || await stacks.BaseFilesAsync(release, cancellationToken) is not { } known)
        {
            return null;
        }

        if (release.BranchName is not { } branch)
        {
            return known;
        }

        try
        {
            return await workingCopies.ResolveCommitAsync(projectId, $"refs/heads/{branch}", cancellationToken) is { } head
                && await workingCopies.ListPathsAtCommitAsync(projectId, head, VersionStackLoader.MaxBaseFiles, cancellationToken) is { } onBranch
                    ? known.Concat(onBranch.Select(PathRules.Normalize)).ToHashSet(StringComparer.Ordinal)
                    : known;
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException)
        {
            LogBranchUnreadable(logger, ex, projectId);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not list the project branch of project {ProjectId}; the files a plan reads are not checked")]
    private static partial void LogBranchUnreadable(ILogger logger, Exception exception, Guid projectId);
}
