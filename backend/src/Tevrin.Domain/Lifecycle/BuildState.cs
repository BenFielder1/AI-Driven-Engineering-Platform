using Tevrin.Domain.Review;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Domain.Lifecycle;

/// <summary>
/// FR-614: a Build project's lifecycle state. It is held only on the project's current <c>pipeline_runs</c> row (the run of
/// its current release version): the stage is the phase, the pack status the project status, and the run's checkpoint,
/// approval mode, <c>review</c> loop counter and extra review cycles the project's. The <c>projects</c> columns of the same
/// names are no longer read or written (FR-615). Changing a value changes the tracked run, so the run's <c>xmin</c> guards the
/// move (409 <c>CONFLICT</c>).
/// </summary>
public sealed class BuildState
{
    /// <summary>The run's loop counter key for the review cycle (D-0.7.0-27).</summary>
    public static readonly string ReviewKey = Phase.Review.ToWire();

    public BuildState(PipelineRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        Run = run;
    }

    /// <summary>The run that holds the state.</summary>
    public PipelineRun Run { get; }

    public Phase Phase => EnumStrings.Parse<Phase>(Run.CurrentStage);

    public ProjectStatus Status => EnumStrings.Parse<ProjectStatus>(Run.PackStatus);

    /// <summary>The lifecycle checkpoint within the current release version (§4.10).</summary>
    public int Checkpoint => Run.Checkpoint;

    public ApprovalMode ApprovalMode
    {
        get => Run.ApprovalMode;
        set => Run.ApprovalMode = value;
    }

    /// <summary>Current review cycle (0 before the first review, §4.5 <c>c</c>): the run's <c>review</c> loop counter.</summary>
    public int ReviewCycle
    {
        get => ReviewCycleOf(Run.Iterations);
        set
        {
            if (!Run.Iterations.TryGetValue(ReviewKey, out var cycle) || cycle != value)
            {
                Run.Iterations = new Dictionary<string, int>(Run.Iterations, StringComparer.Ordinal) { [ReviewKey] = value };
            }
        }
    }

    /// <summary>Extra cycles granted by escalation <c>continue</c> decisions (FR-14); added to max review cycles.</summary>
    public int ExtraReviewCycles
    {
        get => Run.ExtraReviewCycles;
        set => Run.ExtraReviewCycles = value;
    }

    /// <summary>The phase, status and checkpoint as a lifecycle position.</summary>
    public LifecycleState Lifecycle => new(Phase, Status, Checkpoint);

    /// <summary>The review-loop position with the project's <paramref name="maxReviewCycles"/> (D-0.7.0-27, D-0.7.0-30, FR-14).</summary>
    public ReviewLoopState Loop(int maxReviewCycles) => ReviewLoopState.Of(ReviewCycle, maxReviewCycles, ExtraReviewCycles);

    /// <summary>The review cycle held in a run's loop counters (0 when none is recorded).</summary>
    public static int ReviewCycleOf(IReadOnlyDictionary<string, int> iterations)
    {
        ArgumentNullException.ThrowIfNull(iterations);
        return iterations.TryGetValue(ReviewKey, out var cycle) ? cycle : 0;
    }

    /// <summary>
    /// Records <paramref name="state"/> on the run: stage, pack status, checkpoint, and the generic status the pack status maps
    /// to in <paramref name="definition"/> (the run's pinned definition); a final status completes the run at
    /// <paramref name="now"/>, any other reopens it. Only changed values are written.
    /// </summary>
    public void MoveTo(LifecycleState state, PipelineDefinition definition, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(definition);
        Run.CurrentStage = state.Phase.ToWire();
        Run.PackStatus = state.Status.ToWire();
        Run.Status = PipelineRunRules.StoredStatus(definition, Run.PackStatus);
        Run.CompletedAt = PipelineRunRules.IsFinal(Run.Status) ? Run.CompletedAt ?? now : null;
        Run.Checkpoint = state.Version;
    }

    /// <summary>§4.8, FR-14: clears the review state (the cycle to <paramref name="cycle"/>, the extra cycles to 0).</summary>
    public void ClearReviewState(int cycle = ReviewCycleRules.CycleAfterRollback)
    {
        ReviewCycle = cycle;
        ExtraReviewCycles = 0;
    }
}
