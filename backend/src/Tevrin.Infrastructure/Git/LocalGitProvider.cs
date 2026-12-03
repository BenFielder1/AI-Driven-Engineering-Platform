using Microsoft.Extensions.Logging;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Releases;

namespace Tevrin.Infrastructure.Git;

/// <summary>
/// The Local provider (D12): repositories and working copies live under the workspace root on the data volume, so
/// the flow works offline. The test passes when the root is writable and the git CLI runs. The default branch is
/// created with the local repository, so it always "exists".
/// </summary>
internal sealed partial class LocalGitProvider(IWorkspaceStore workspaces, IGitCli git, IWorkingCopies workingCopies, ILogger<LocalGitProvider> logger) : IGitProvider
{
    public GitProvider Kind => GitProvider.Local;

    public async Task<GitTestResult> TestConnectionAsync(GitConnectionSettings settings, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var root = workspaces.Root;
        try
        {
            Directory.CreateDirectory(root);
            var probe = Path.Combine(root, $".tevrin-write-test-{Guid.NewGuid():N}");
            await File.WriteAllTextAsync(probe, "ok", cancellationToken);
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogNotWritable(logger, ex, settings.ProjectId, root);
            // The server path stays in the log; the reason shown to the project Owner is generic.
            return GitTestResult.Failed("The workspace folder on the Tevrin server isn't writable. Ask an admin to check the Workspaces:Root setting and its volume.");
        }

        if (await git.GetVersionAsync(cancellationToken) is null)
        {
            return GitTestResult.Failed(
                "The git command-line tool isn't installed on the Tevrin server, so local repositories can't be created.",
                reachable: true,
                writable: true,
                defaultBranchExists: true);
        }

        return new GitTestResult(true, true, true, true, null);
    }

    /// <summary>
    /// FR-35 (D12): the repository is the working copy itself, on the data volume: created with an empty initial commit on
    /// the default branch, then the project branch is created from it and checked out.
    /// </summary>
    public async Task<GitOutcome> PrepareWorkingCopyAsync(GitConnectionSettings settings, string branchName, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            await workingCopies.InitAsync(settings.ProjectId, settings.DefaultBranch, cancellationToken);
            await workingCopies.CheckoutBranchAsync(settings.ProjectId, settings.DefaultBranch, branchName, cancellationToken);
            return GitOutcome.Success;
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
        {
            LogPrepareFailed(logger, ex, settings.ProjectId);
            // The server path stays in the log; the reason shown to users is generic.
            return GitOutcome.Failed("The local repository could not be prepared on the Tevrin server. Ask an admin to check the server log and the Workspaces:Root volume.");
        }
    }

    /// <summary>A Local repository has no remote: the commit is already where it belongs.</summary>
    public Task<GitOutcome> PublishBranchAsync(GitConnectionSettings settings, string branchName, string? token, CancellationToken cancellationToken) =>
        Task.FromResult(GitOutcome.Success);

    /// <summary>FR-35 (D12): a Local project has no PR to open; its "PR" is the branch comparison the caller records.</summary>
    public Task<PullRequestOutcome> OpenPullRequestAsync(GitConnectionSettings settings, PullRequestRequest request, string? token, CancellationToken cancellationToken) =>
        Task.FromResult(PullRequestOutcome.Opened(null, null, reused: false));

    public string ComparisonBaseRef(GitConnectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return $"refs/heads/{settings.DefaultBranch}";
    }

    /// <summary>
    /// FR-42 amended by FR-64, FR-43 (D12): the repository is the working copy, so the release is local Git work: the release
    /// tag already containing the version branch is a no-op; the tag on another commit fails with <c>TAG_EXISTS</c> and
    /// nothing is merged; otherwise merge the branch into the default branch (<c>--no-ff</c>, hooks off; a conflict is listed
    /// and aborted) and create the annotated tag on the merge commit.
    /// </summary>
    public async Task<ReleaseOutcome> ReleaseAsync(GitConnectionSettings settings, ReleaseRequest request, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(request);
        var id = settings.ProjectId;
        try
        {
            if (await workingCopies.ResolveCommitAsync(id, $"refs/heads/{request.Branch}", cancellationToken) is not { } head)
            {
                return ReleaseOutcome.Failed(ErrorCodes.GitError, $"The project branch '{request.Branch}' doesn't exist in the local repository.", transient: false);
            }

            // FR-64: reused only when the tag points at the commit that merged the branch (not merely one containing it).
            var found = await workingCopies.TagAsync(id, request.Tag, cancellationToken);
            var existing = found is null
                ? null
                : new ExistingReleaseTag(
                    found.Tag,
                    await workingCopies.FindMergeCommitAsync(id, $"refs/heads/{settings.DefaultBranch}", head, cancellationToken) == found.Commit);
            var decision = ReleaseRules.DecideTag(request.Tag, existing);
            if (decision.IsFailure)
            {
                return ReleaseOutcome.Failed(decision.Error!.Code, decision.Error.Message, transient: false);
            }

            if (decision.Value)
            {
                return ReleaseOutcome.Released(found!.Commit, request.Tag, alreadyTagged: true);
            }

            if (!request.Merge)
            {
                // FR-65 manual (and the merge poll): never merge; a branch someone else merged into the default branch is
                // tagged on the commit that brought it in (first-parent history; the head itself after a fast-forward).
                var mergedBySomeone = await workingCopies.FindMergeCommitAsync(id, $"refs/heads/{settings.DefaultBranch}", head, cancellationToken);
                if (mergedBySomeone is null)
                {
                    return ReleaseOutcome.Awaiting(
                        $"The merge strategy is manual: Tevrin never merges. Merge {request.Branch} into {settings.DefaultBranch} in the local repository.", refused: false);
                }

                if (request.OnMerged is { } recordMerge)
                {
                    await recordMerge(mergedBySomeone, cancellationToken);
                }

                await workingCopies.CreateTagAsync(id, request.Tag, mergedBySomeone, request.TagMessage, cancellationToken);
                return ReleaseOutcome.Released(mergedBySomeone, request.Tag, alreadyTagged: false) with { MergedExternally = true, MergedHead = head };
            }

            // §4.21: only the commit the production migrations ran on is merged.
            if (request.HeadMovedSinceMigrations(head) is { } moved)
            {
                return moved;
            }

            var merged = await workingCopies.MergeIntoDefaultAsync(
                id, settings.DefaultBranch, request.Branch, request.MergeMessage, cancellationToken);
            if (!merged.Merged)
            {
                return ReleaseOutcome.Conflicted(
                    merged.Conflicts,
                    $"Merging {request.Branch} into {settings.DefaultBranch} conflicts in {merged.Conflicts.Count} file(s). Resolve them on the project branch, then retry the release.");
            }

            if (request.OnMerged is { } onMerged)
            {
                await onMerged(merged.Sha!, cancellationToken);
            }

            await workingCopies.CreateTagAsync(id, request.Tag, merged.Sha!, request.TagMessage, cancellationToken);
            return ReleaseOutcome.Released(merged.Sha!, request.Tag, alreadyTagged: false);
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
        {
            LogReleaseFailed(logger, ex, id);
            // The server path stays in the log; the reason shown to users is generic. A git command failure (e.g. a timeout)
            // may pass on a retry; an unusable working copy won't.
            return ReleaseOutcome.Failed(
                ErrorCodes.GitError,
                "The local repository could not be merged or tagged on the Tevrin server. Ask an admin to check the server log.",
                transient: ex is GitCommandException or IOException);
        }
    }

    /// <summary>FR-61: the tag in the local repository on the data volume; a project whose repository doesn't exist yet has no tags.</summary>
    public async Task<TagLookup> FindTagAsync(GitConnectionSettings settings, string tag, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            return await workingCopies.TagAsync(settings.ProjectId, tag, cancellationToken) is null ? TagLookup.Missing : TagLookup.Found;
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
        {
            LogReleaseFailed(logger, ex, settings.ProjectId);
            return TagLookup.Failed("The local repository could not be read on the Tevrin server. Ask an admin to check the server log.", transient: true);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Releasing the local repository of project {ProjectId} failed")]
    private static partial void LogReleaseFailed(ILogger logger, Exception exception, Guid projectId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Preparing the local repository of project {ProjectId} failed")]
    private static partial void LogPrepareFailed(ILogger logger, Exception exception, Guid projectId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace root {Root} is not writable (project {ProjectId})")]
    private static partial void LogNotWritable(ILogger logger, Exception exception, Guid projectId, string root);
}
