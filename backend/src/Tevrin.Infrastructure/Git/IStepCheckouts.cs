using Tevrin.Domain.Execution;

namespace Tevrin.Infrastructure.Git;

/// <summary>
/// A step's own checkout: a detached Git worktree at <see cref="Path"/>. <see cref="BaseCommit"/> is the full SHA it started
/// from (its <c>HEAD</c>, which never moves); <see cref="Reused"/>: it was already there at that commit, with its edits.
/// </summary>
public sealed record StepCheckout(Guid ProjectId, Guid StepId, string Path, string BaseCommit, bool Reused)
{
    /// <summary>
    /// FR-632: the agent run whose edits the restored checkpoint holds completely
    /// (<see cref="IStepCheckouts.CheckpointAsync"/>), or <c>null</c> when it was saved while a run was still going.
    /// </summary>
    public Guid? FinishedRun { get; init; }
}

/// <summary>What a step did to a file.</summary>
public enum StepFileChangeKind
{
    Added = 0,
    Modified = 1,
    Deleted = 2,
}

/// <summary>
/// A file a step changed. <see cref="Content"/> is its complete text now, <c>null</c> when it was deleted or isn't text the
/// tools could have written (<see cref="Binary"/>).
/// </summary>
public sealed record StepFileChange(string Path, StepFileChangeKind Kind, string? Content, bool Binary = false);

/// <summary>How <see cref="IStepCheckouts.JoinAsync"/> ended.</summary>
public enum StepJoinStatus
{
    /// <summary>The change is on the branch as one new commit.</summary>
    Joined = 0,

    /// <summary>The branch already had the step's commit (a redelivery); nothing was done.</summary>
    AlreadyJoined = 1,

    /// <summary>The change conflicts with the branch, or the branch no longer holds the commit it started from; nothing was changed.</summary>
    DoesNotApply = 2,

    /// <summary>The branch is no longer at the expected commit; nothing was changed.</summary>
    BranchMoved = 3,
}

/// <summary>The step's commit when it is on the branch, else the conflicting paths (none when the base commit is gone).</summary>
public sealed record StepJoinResult(StepJoinStatus Status, StepCommitResult? Commit, IReadOnlyList<string> Conflicts);

/// <summary>
/// Runs a join inside the working copy's lock, e.g. in a database transaction that first checks the step again. A guard that
/// doesn't call <paramref name="join"/> leaves the branch as it is, and its own result is returned.
/// </summary>
public delegate Task<StepJoinResult> StepJoinGuard(Func<Task<StepJoinResult>> join);

/// <summary>
/// FR-637: what a step's change would do to the branch's newest commit <see cref="Head"/>: the files it changes there, or the
/// conflicting paths. <see cref="Changes"/> is <c>null</c> when it doesn't apply, and empty when the branch already has the change.
/// </summary>
public sealed record StepJoinPreview(string Head, IReadOnlyList<StepFileChange>? Changes, IReadOnlyList<string> Conflicts);

/// <summary>
/// The checkouts execution steps work in (FR-630, FR-632, FR-633, §4.137): a Git worktree per step beside the working copies,
/// so nothing reaches the project's working copy before the step joins its branch. A step's edits are saved as a checkpoint:
/// a commit on <see cref="CheckpointRef"/>, a private ref that is never pushed, whose parent is the step's base commit. Every
/// operation holds the project's lock only for its own Git commands, never while a step works. One step's operations must
/// not overlap each other or its edits.
/// </summary>
public interface IStepCheckouts
{
    /// <summary>The ref that holds a step's checkpoint: <c>refs/tevrin/steps/&lt;stepId&gt;</c>.</summary>
    static string CheckpointRef(Guid stepId) => $"refs/tevrin/steps/{stepId:D}";

    /// <summary>
    /// The step's checkout at <paramref name="baseCommit"/>: created, reused with its edits when it is already at that
    /// commit, or moved to that commit without them. A checkpoint is neither used nor dropped: for a clean start call
    /// <see cref="DropAsync"/> first, to go on from the checkpoint call <see cref="RestoreAsync"/> instead.
    /// </summary>
    Task<StepCheckout> OpenAsync(Guid projectId, Guid stepId, string baseCommit, CancellationToken cancellationToken);

    /// <summary>
    /// The step's checkout exactly as its checkpoint was, on the commit that one started from; created when it is gone.
    /// Edits made since are lost. <c>null</c>: the step has no checkpoint.
    /// </summary>
    Task<StepCheckout?> RestoreAsync(Guid projectId, Guid stepId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the step's edits as its checkpoint (no hooks run, no branch moves) and returns its commit. Without edits there
    /// is no checkpoint: the ref is removed and <c>null</c> returned. <paramref name="editedPaths"/> are the files edited
    /// since the checkout was opened or restored (naming one again is fine); what an earlier checkpoint saved stays in it. Only
    /// these are looked at: git's line-ending rules can make a file nobody touched look changed. <paramref name="finishedRun"/>:
    /// the agent run that is over and whose edits are all in it, recorded in the checkpoint (<see cref="StepCheckout.FinishedRun"/>).
    /// </summary>
    Task<string?> CheckpointAsync(Guid projectId, Guid stepId, IEnumerable<string> editedPaths, CancellationToken cancellationToken, Guid? finishedRun = null);

    /// <summary>The current content of <paramref name="paths"/> in <paramref name="checkout"/>, in that order (as <see cref="IWorkingCopies.ReadAsync"/>).</summary>
    Task<IReadOnlyList<WorkingFileContent>> ReadAsync(StepCheckout checkout, IEnumerable<string> paths, CancellationToken cancellationToken);

    /// <summary>
    /// The files that differ between <paramref name="baseCommit"/> and what the last <see cref="CheckpointAsync"/> or
    /// <see cref="RestoreAsync"/> left, sorted, with their complete text.
    /// </summary>
    Task<IReadOnlyList<StepFileChange>> ListChangesAsync(Guid projectId, Guid stepId, string baseCommit, CancellationToken cancellationToken);

    /// <summary>
    /// FR-637: what <see cref="JoinAsync"/> would put on <paramref name="branch"/> now, for the Guardian; nothing is changed.
    /// </summary>
    Task<StepJoinPreview> PreviewJoinAsync(Guid projectId, string branch, string checkpoint, CancellationToken cancellationToken);

    /// <summary>
    /// Puts the change of <paramref name="checkpoint"/> (a commit from <see cref="CheckpointAsync"/>) on top of
    /// <paramref name="branch"/> as one commit with <paramref name="message"/>, which must carry the step trailer
    /// (<see cref="CodeGeneration.CommitMessage"/>): a step whose trailer is on the branch is never committed twice. The
    /// working copy is left clean on the branch. A change that doesn't fit changes nothing. Renames are not followed. With
    /// <paramref name="expectedHead"/> (the previewed commit) it joins only while the branch is still there.
    /// <paramref name="guard"/> runs once the project's lock is held, so it never waits for a fetch or a push. It must not call
    /// this interface or <see cref="IWorkingCopies"/>: the lock isn't re-entrant.
    /// </summary>
    Task<StepJoinResult> JoinAsync(
        Guid projectId, string branch, Guid stepId, string checkpoint, StepCommitMessage message, CancellationToken cancellationToken, string? expectedHead = null, StepJoinGuard? guard = null);

    /// <summary>Removes the step's checkout and checkpoint, whichever exist.</summary>
    Task DropAsync(Guid projectId, Guid stepId, CancellationToken cancellationToken);

    /// <summary>
    /// For host start, before any step runs: removes the checkouts left by an earlier process and returns how many. The
    /// checkpoints stay, so <see cref="RestoreAsync"/> brings a step's edits back. Failures are logged, not thrown.
    /// </summary>
    Task<int> RemoveLeftoversAsync(CancellationToken cancellationToken);
}
