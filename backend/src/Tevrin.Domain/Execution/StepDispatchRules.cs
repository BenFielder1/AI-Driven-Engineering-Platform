namespace Tevrin.Domain.Execution;

/// <summary>
/// What the scheduler reads about a project before it starts steps (FR-636). <see cref="JobSteps"/> are the numbers of the
/// steps with a queued or running job of their own; <see cref="DispatcherActive"/>: another execution job that names no step
/// is queued or running. <see cref="HeldBy"/>: steps whose job ended without succeeding, with nobody starting execution since.
/// <see cref="ReplacedPlanActive"/>: a job of a step that isn't in the plan any more is still active.
/// </summary>
public sealed record StepDispatchFacts(
    IReadOnlyList<StepState> Steps,
    IReadOnlyCollection<int> JobSteps,
    bool DispatcherActive,
    bool Paused,
    StepStartLimits Limits,
    IReadOnlyList<int>? HeldBy = null,
    bool ReplacedPlanActive = false)
{
    public bool OnHold => HeldBy is { Count: > 0 };
}

public enum StepDispatchMode
{
    /// <summary>Nothing starts now; whatever is active schedules again when it ends.</summary>
    Wait = 0,

    /// <summary>The execution job that names no step does the work itself, one step at a time, as in 1.0.0.</summary>
    OneAtATime = 1,

    /// <summary>The steps in <see cref="StepDispatch.Starts"/> each get a job of their own.</summary>
    Parallel = 2,
}

/// <summary>How a project's steps go on; <see cref="Starts"/> is only filled for <see cref="StepDispatchMode.Parallel"/>.</summary>
public sealed record StepDispatch(StepDispatchMode Mode, IReadOnlyList<int> Starts)
{
    public static StepDispatch Wait { get; } = new(StepDispatchMode.Wait, []);

    public static StepDispatch OneAtATime { get; } = new(StepDispatchMode.OneAtATime, []);
}

/// <summary>
/// FR-636, §4.137: who starts the next steps. Work done by the job that names no step and work done by step jobs never
/// overlap: the first waits for the last step job to end, and no step job starts while it is active.
/// </summary>
public static class StepDispatchRules
{
    public static StepDispatch Decide(StepDispatchFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.DispatcherActive || facts.ReplacedPlanActive)
        {
            return StepDispatch.Wait;
        }

        var oneAtATime = facts.Limits.MaxParallelSteps == ParallelSteps.MinSetting || ParallelSteps.RunsOneAtATime(facts.Steps);
        if (facts.JobSteps.Count == 0)
        {
            // Also: every step is done (the completion follow-up is that job's), or it was interrupted in a step it ran itself.
            if (oneAtATime
                || ExecutionRules.AllCompleted([.. facts.Steps.Select(s => s.Status)])
                || facts.Steps.Any(s => s.Status == StepStatus.InProgress))
            {
                return StepDispatch.OneAtATime;
            }
        }
        else if (oneAtATime)
        {
            return StepDispatch.Wait;
        }

        return facts.Paused || facts.OnHold
            ? StepDispatch.Wait
            : new StepDispatch(StepDispatchMode.Parallel, ParallelSteps.NextStarts(WithJobs(facts), facts.Limits));
    }

    /// <summary>
    /// Whether the job of step <paramref name="number"/> may start it now. The facts leave out that job itself, and
    /// <see cref="StepDispatchFacts.OnHold"/> doesn't count: a retried dead letter is somebody starting it.
    /// </summary>
    public static bool MayStart(StepDispatchFacts facts, int number)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return !facts.DispatcherActive && !facts.Paused && ParallelSteps.NextStarts(WithJobs(facts), facts.Limits).Contains(number);
    }

    /// <summary>The steps, with one that has a job counted as running even before the job has started it.</summary>
    public static IReadOnlyList<StepState> WithJobs(StepDispatchFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return
        [
            .. facts.Steps.Select(s => s.Status is StepStatus.Pending or StepStatus.Rejected && facts.JobSteps.Contains(s.Number)
                ? s with { Status = StepStatus.InProgress }
                : s),
        ];
    }
}
