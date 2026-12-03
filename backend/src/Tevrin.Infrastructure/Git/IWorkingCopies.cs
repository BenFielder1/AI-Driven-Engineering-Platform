using Tevrin.Domain.Execution;

namespace Tevrin.Infrastructure.Git;

/// <summary>
/// The project working copies on the data volume (§5: <c>{Workspaces:Root}/{projectId}</c>), whatever the provider (FR-31,
/// FR-34, FR-35). The provider puts the repository there (Local: <c>git init</c>; GitHub: a clone, phase 9); everything
/// after that — reading the declared files, writing and committing an accepted step — is the same local Git work.
/// Operations on one project are serialised (single API replica, §9). Paths are resolved strictly inside the working copy
/// and never through a symbolic link or junction.
/// </summary>
public interface IWorkingCopies
{
    string PathFor(Guid projectId);

    /// <summary>The working copy has a <c>.git</c> directory.</summary>
    bool IsRepository(Guid projectId);

    /// <summary>Creates the repository if absent: <c>git init</c> on <paramref name="defaultBranch"/> with an empty initial commit (Local provider).</summary>
    Task InitAsync(Guid projectId, string defaultBranch, CancellationToken cancellationToken);

    /// <summary>Creates <paramref name="branch"/> from <paramref name="defaultBranch"/> if it doesn't exist and checks it out.</summary>
    Task CheckoutBranchAsync(Guid projectId, string defaultBranch, string branch, CancellationToken cancellationToken);

    /// <summary>
    /// FR-35 (GitHub): clones <paramref name="remote"/> into the working copy if it isn't a repository yet; otherwise points
    /// <c>origin</c> at the remote's (clean) URL and fetches. The remote's credentials are used for this command only.
    /// </summary>
    Task SyncFromRemoteAsync(Guid projectId, GitRemote remote, CancellationToken cancellationToken);

    /// <summary>
    /// FR-73, §8 Testing (Local import): copies the Git repository at <paramref name="sourcePath"/> (a directory on the
    /// server, already checked to be under the import root) into the project's working copy with its history and tags
    /// (<c>git clone --no-hardlinks</c>), then removes the clone's remote so the working copy stands alone like any Local
    /// repository. The working copy must not exist yet. Throws <see cref="WorkingCopyException"/> when the source isn't a
    /// repository with a commit, <see cref="GitCommandException"/> when git fails.
    /// </summary>
    Task<ImportedRepository> ImportLocalAsync(Guid projectId, string sourcePath, CancellationToken cancellationToken);

    /// <summary>
    /// FR-35 (GitHub): checks out <paramref name="branch"/>; if it doesn't exist locally it is created from the remote project
    /// branch if one exists (an earlier push), else from the remote default branch. Never resets an existing local branch.
    /// </summary>
    Task CheckoutRemoteBranchAsync(Guid projectId, string defaultBranch, string branch, CancellationToken cancellationToken);

    /// <summary>FR-34: pushes <paramref name="branch"/> to the same branch on <paramref name="remote"/> (fast-forward only). The result is returned, not thrown.</summary>
    Task<GitCommandResult> PushBranchAsync(Guid projectId, string branch, GitRemote remote, CancellationToken cancellationToken);

    /// <summary>
    /// FR-35/FR-36: the commits on <paramref name="branch"/> not on <paramref name="baseRef"/> (newest first) and the files
    /// changed since their merge base, capped at <paramref name="maxCommits"/>/<paramref name="maxFiles"/>. <c>null</c> when
    /// there is no repository or either ref is missing.
    /// </summary>
    Task<BranchComparison?> CompareAsync(Guid projectId, string baseRef, string branch, int maxCommits, int maxFiles, CancellationToken cancellationToken);

    /// <summary>
    /// FR-38: the files committed on <paramref name="branch"/> (path and size, path order, at most
    /// <paramref name="maxEntries"/>; unsafe paths skipped), or <c>null</c> when there is no repository or no such branch.
    /// </summary>
    Task<IReadOnlyList<Domain.Review.RepositoryFile>?> ListFilesAsync(Guid projectId, string branch, int maxEntries, CancellationToken cancellationToken);

    /// <summary>
    /// §4.11: the paths of the files in commit <paramref name="commit"/> (path order, at most <paramref name="maxEntries"/>,
    /// unsafe paths skipped), or <c>null</c> when there is no repository or the commit isn't in it.
    /// </summary>
    Task<IReadOnlyList<string>?> ListPathsAtCommitAsync(Guid projectId, string commit, int maxEntries, CancellationToken cancellationToken);

    /// <summary>
    /// FR-118, FR-128: the text of <paramref name="paths"/> in commit <paramref name="commit"/> (e.g. the manifests the stack
    /// detector reads at a version's base commit). Missing, binary (a NUL byte) and unsafe paths, and files longer than
    /// <paramref name="maxBytes"/>, are left out; empty when there is no repository or the commit isn't in it.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> ReadTextAtCommitAsync(Guid projectId, string commit, IReadOnlyList<string> paths, long maxBytes, CancellationToken cancellationToken);

    /// <summary>
    /// FR-38: the committed content of <paramref name="paths"/> on <paramref name="branch"/> (not the working tree, so
    /// uncommitted leftovers are never reviewed). Missing and binary files (a NUL byte) are left out.
    /// </summary>
    Task<IReadOnlyList<Domain.Review.SourceFile>> ReadCommittedAsync(Guid projectId, string branch, IReadOnlyList<string> paths, CancellationToken cancellationToken);

    /// <summary>FR-31: the current content of <paramref name="paths"/> in the working copy.</summary>
    Task<IReadOnlyList<WorkingFileContent>> ReadAsync(Guid projectId, IEnumerable<string> paths, CancellationToken cancellationToken);

    /// <summary>The repository's rules file (<c>.tevrin/rules.md</c>, else the pre-0.8.0 <c>.aide/rules.md</c>; FR-326), or <c>null</c>.</summary>
    Task<string?> ReadRulesAsync(Guid projectId, CancellationToken cancellationToken);

    /// <summary>D17: the commit on <paramref name="branch"/> that carries the step's trailer, or <c>null</c>.</summary>
    Task<StepCommitResult?> FindStepCommitAsync(Guid projectId, string branch, Guid stepId, CancellationToken cancellationToken);

    /// <summary>
    /// FR-34: writes <paramref name="files"/> and commits them on <paramref name="branch"/> with <paramref name="message"/>,
    /// unless the step's commit already exists (then that commit is returned, nothing is written).
    /// </summary>
    Task<StepCommitResult> CommitStepAsync(
        Guid projectId, string branch, Guid stepId, IReadOnlyList<ProducedFile> files, StepCommitMessage message, CancellationToken cancellationToken);

    /// <summary>
    /// FR-42 (Local): merges <paramref name="branch"/> into <paramref name="defaultBranch"/> with a merge commit
    /// (<c>--no-ff</c>, hooks off) titled <paramref name="message"/>. On a conflict the conflicting files are listed and the
    /// merge is aborted (FR-43), leaving the default branch unchanged. The project branch is checked out again either way.
    /// </summary>
    Task<MergeResult> MergeIntoDefaultAsync(Guid projectId, string defaultBranch, string branch, string message, CancellationToken cancellationToken);

    /// <summary>
    /// FR-43 (GitHub): the files that conflict when <paramref name="headRef"/> is merged into <paramref name="baseRef"/>, found
    /// with a trial merge that is aborted (nothing is committed); empty when they merge cleanly.
    /// </summary>
    Task<IReadOnlyList<string>> TrialMergeConflictsAsync(Guid projectId, string baseRef, string headRef, CancellationToken cancellationToken);

    /// <summary>The commit <paramref name="revision"/> names in the working copy, or <c>null</c> (no repository, unknown revision).</summary>
    Task<string?> ResolveCommitAsync(Guid projectId, string revision, CancellationToken cancellationToken);

    /// <summary>Whether commit <paramref name="ancestor"/> is <paramref name="descendant"/> or one of its ancestors (false if either is unknown).</summary>
    Task<bool> IsAncestorAsync(Guid projectId, string ancestor, string descendant, CancellationToken cancellationToken);

    /// <summary>
    /// FR-65 (Local merged by someone else): the commit on <paramref name="defaultRef"/>'s first-parent history that brought
    /// <paramref name="head"/> in — the oldest first-parent commit that contains it (the merge commit; <paramref name="head"/>
    /// itself after a fast-forward); <c>null</c> when <paramref name="defaultRef"/> doesn't contain it.
    /// </summary>
    Task<string?> FindMergeCommitAsync(Guid projectId, string defaultRef, string head, CancellationToken cancellationToken);

    /// <summary>The local tag <paramref name="tag"/> with its (peeled) commit; <c>null</c> when it or the repository doesn't exist.</summary>
    Task<ReleaseTagRef?> TagAsync(Guid projectId, string tag, CancellationToken cancellationToken);

    /// <summary>
    /// FR-42: creates the annotated release tag <paramref name="tag"/> on <paramref name="commit"/>. A local tag of that
    /// name pointing elsewhere (left by an attempt whose push failed) is replaced: only published tags are never moved.
    /// </summary>
    Task CreateTagAsync(Guid projectId, string tag, string commit, string message, CancellationToken cancellationToken);

    /// <summary>
    /// FR-64 (GitHub): the tag <paramref name="tag"/> on <paramref name="remote"/> (zero or one entry, peeled commit), or a
    /// failure (redacted git output). A tag found there is fetched, so its commit can be inspected locally.
    /// </summary>
    Task<RemoteReleaseTags> RemoteTagAsync(Guid projectId, string tag, GitRemote remote, CancellationToken cancellationToken);

    /// <summary>FR-42 (GitHub): pushes the release tag to <paramref name="remote"/>. The result is returned (redacted), not thrown.</summary>
    Task<GitCommandResult> PushTagAsync(Guid projectId, string tag, GitRemote remote, CancellationToken cancellationToken);

    /// <summary>
    /// FR-82: commits, merges and tags in the project's working copy are made as <paramref name="identity"/> from now on
    /// (<c>null</c>: Tevrin). Set by the provider each time it prepares the working copy (in memory; prepared again after a
    /// restart before any commit).
    /// </summary>
    void UseCommitIdentity(Guid projectId, GitCommitIdentity? identity);
}
