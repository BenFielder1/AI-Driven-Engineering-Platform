namespace Tevrin.Domain.Execution;

/// <summary>What happens to a step when its accepted change joins the project branch (FR-637).</summary>
public enum StepJoinAction
{
    /// <summary>The change applied; the step is completed.</summary>
    Complete = 0,

    /// <summary>The step runs again from the branch's newest commit.</summary>
    RunAgain = 1,

    /// <summary>The step runs again from the branch's newest commit, with no other step running.</summary>
    RunAlone = 2,

    /// <summary>It failed even alone, so it counts as a rejected attempt.</summary>
    Reject = 3,
}

/// <summary>
/// FR-637: what to store on the step after a join. <see cref="Attempt"/> is set so that the next
/// <see cref="StepRules.BeginAttempt"/> gives a repeated run the number it had: joining never uses up a Guardian retry.
/// With <see cref="StartClean"/> the checkpoint, worktree and base commit are dropped.
/// </summary>
public sealed record StepJoinOutcome(StepJoinAction Action, StepStatus Status, int Attempt, int JoinFailures, bool StartClean);

/// <summary>FR-637, §4.137 Join: the outcome of applying a step's change to the branch's newest commit.</summary>
public static class StepJoinRules
{
    /// <summary>After this many failed joins a step runs alone (<see cref="StepState.RunsAlone"/>).</summary>
    public const int FailuresBeforeAlone = 2;

    /// <summary>
    /// <paramref name="attempt"/> is the running attempt and <paramref name="joinFailures"/> the step's failed joins so far.
    /// A step that ran alone and still doesn't fit (someone else pushed to the branch) is rejected like any failed attempt, so
    /// it can't run for ever. The count goes back to 0 when the step completes, is unblocked or is rolled back.
    /// </summary>
    public static StepJoinOutcome AfterJoin(bool applied, int attempt, int joinFailures)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(joinFailures);
        if (applied)
        {
            return new StepJoinOutcome(StepJoinAction.Complete, StepStatus.Completed, attempt, JoinFailures: 0, StartClean: false);
        }

        var failures = joinFailures + 1;
        return failures > FailuresBeforeAlone
            ? new StepJoinOutcome(StepJoinAction.Reject, StepRules.OnRejected(attempt).NewStatus, attempt, failures, StartClean: true)
            : new StepJoinOutcome(
                failures == FailuresBeforeAlone ? StepJoinAction.RunAlone : StepJoinAction.RunAgain,
                StepStatus.Pending,
                attempt - 1,
                failures,
                StartClean: true);
    }
}
