using System.Globalization;
using Tevrin.Domain.Stack;

namespace Tevrin.Domain.Execution;

/// <summary>
/// What limits new starts (§4.137): the project's setting (1 to 3), whether a provider rate limit is still in force, and
/// whether the disk is too full for steps beside each other (§9.3). <see cref="HeldBy"/> are the steps whose jobs failed for
/// good: then nothing starts until somebody starts execution again.
/// </summary>
public sealed record StepStartLimits(int MaxParallelSteps, bool RateLimited = false, bool LowDiskSpace = false)
{
    public IReadOnlyList<int> HeldBy { get; init; } = [];
}

/// <summary>Why a step isn't started (FR-638).</summary>
public enum StepWaitKind
{
    /// <summary>A step it depends on isn't completed.</summary>
    Dependencies = 0,

    /// <summary>A blocked step stops new starts.</summary>
    BlockedStep = 1,

    /// <summary>A provider rate limit stops new starts.</summary>
    RateLimit = 2,

    /// <summary>It clashes with a running step.</summary>
    Clash = 3,

    /// <summary>As many steps run as may run at once.</summary>
    Limit = 4,

    /// <summary>Too little disk space is free for another worktree, so steps run one at a time (§9.3).</summary>
    DiskSpace = 5,

    /// <summary>A step's job failed for good, and nobody has started execution since.</summary>
    OnHold = 6,
}

/// <summary>FR-638: why a step waits, in words that follow "Step 4 waits:", and the steps it waits for.</summary>
public sealed record StepWait(StepWaitKind Kind, IReadOnlyList<int> Steps, string Reason);

/// <summary>FR-638: a step's status, and why it waits (<c>null</c>: it doesn't, or it starts next).</summary>
public sealed record StepProgress(int Number, StepStatus Status, StepWait? Wait);

/// <summary>FR-638: the steps of a plan as the Execution page shows them. <see cref="CurrentStepNumber"/> is the lowest running step.</summary>
public sealed record ExecutionProgress(IReadOnlyList<StepProgress> Steps, IReadOnlyList<int> RunningStepNumbers)
{
    public int? CurrentStepNumber => RunningStepNumbers.Count == 0 ? null : RunningStepNumbers[0];
}

/// <summary>
/// FR-636, §4.137: which steps start, and why the others wait. A step counts as running from its start until its change has
/// joined the branch (<c>in_progress</c>). The caller handles pause and the token budget, as for one step at a time.
/// </summary>
public static class ParallelSteps
{
    public const int MinSetting = 1;

    public const int MaxSetting = 3;

    /// <summary>§9.3: below this much free disk space (1 GB) no step starts beside another.</summary>
    public const long MinFreeDiskBytes = 1L << 30;

    /// <summary>Whether <paramref name="freeBytes"/> is too little for steps beside each other; unknown (<c>null</c>) isn't.</summary>
    public static bool IsLowDiskSpace(long? freeBytes) => freeBytes < MinFreeDiskBytes;

    /// <summary>
    /// The steps to start now, in start order. With a setting of 1, or an older plan (<see cref="RunsOneAtATime"/>), it is the
    /// step <see cref="StepRules.NextStep"/> picks.
    /// </summary>
    public static IReadOnlyList<int> NextStarts(IReadOnlyCollection<StepState> steps, StepStartLimits limits)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfLessThan(limits.MaxParallelSteps, MinSetting);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limits.MaxParallelSteps, MaxSetting);
        if (limits.RateLimited || limits.HeldBy.Count > 0 || steps.Any(s => s.Status == StepStatus.Blocked))
        {
            return [];
        }

        if (limits.MaxParallelSteps == 1 || RunsOneAtATime(steps))
        {
            return StepRules.NextStep(steps) is { } next ? [next] : [];
        }

        var running = steps.Where(s => s.Status == StepStatus.InProgress).ToList();
        if (NextAlone(steps) is { } alone)
        {
            // FR-637: other steps would keep it waiting, so nothing starts before it. Running steps always finish, so it gets its turn.
            return running.Count == 0 ? [alone.Number] : [];
        }

        var most = limits.LowDiskSpace ? 1 : limits.MaxParallelSteps;
        var starts = new List<int>();
        foreach (var step in ReadyInOrder(steps))
        {
            if (running.Count >= most)
            {
                break;
            }

            if (running.All(r => Clash(step, r) is null))
            {
                running.Add(step);
                starts.Add(step.Number);
            }
        }

        return starts;
    }

    /// <summary>
    /// FR-635: whether the plan is an older one, with none of the new fields on any step, so its steps run one at a time. Build-fix
    /// steps come from a plan of their own, so they are judged apart from the plan's steps.
    /// </summary>
    public static bool RunsOneAtATime(IReadOnlyCollection<StepState> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Where(s => s.Status is not (StepStatus.Completed or StepStatus.Invalidated))
            .Select(s => s.Origin)
            .Distinct()
            .Any(origin => !steps.Any(s => s.Origin == origin && s.UsesPlanFields));
    }

    private static IEnumerable<StepState> ReadyInOrder(IReadOnlyCollection<StepState> steps) =>
        steps.Where(s => IsReady(s, steps)).OrderBy(s => s.Status == StepStatus.Rejected ? 0 : 1).ThenBy(s => s.Number);

    /// <summary>FR-637: the ready step that runs next, with no other beside it, or <c>null</c>.</summary>
    private static StepState? NextAlone(IReadOnlyCollection<StepState> steps) => ReadyInOrder(steps).FirstOrDefault(s => s.RunsAlone);

    /// <summary>§4.137: pending or rejected, with every dependency completed.</summary>
    public static bool IsReady(StepState step, IReadOnlyCollection<StepState> steps)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(steps);
        return step.Status is StepStatus.Pending or StepStatus.Rejected && OpenDependencies(step, steps).Count == 0;
    }

    /// <summary>
    /// §4.137: why <paramref name="step"/> can't run beside <paramref name="other"/> ("shares App.tsx with step 3"), or
    /// <c>null</c> when it can. Whether there is a reason doesn't depend on the order of the two.
    /// </summary>
    public static string? Clash(StepState step, StepState other)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(other);
        var with = $"step {Number(other.Number)}";
        if (step.RunsAlone)
        {
            return $"runs alone, after {with}, because its change twice didn't fit the branch";
        }

        if (other.RunsAlone)
        {
            return $"{with} runs alone, because its change twice didn't fit the branch";
        }

        if (step.DeclaredPaths.Count == 0)
        {
            return $"names no files, so it can't run beside {with}";
        }

        if (other.DeclaredPaths.Count == 0)
        {
            return $"{with} names no files, so nothing can run beside it";
        }

        if (FirstCommon(step.DeclaredPaths, other.DeclaredPaths) is { } file)
        {
            return $"shares {FileName(file)} with {with}";
        }

        if (StackSharedResources.Common(step.Shared, other.Shared) is { } resource)
        {
            return $"shares {resource} with {with}";
        }

        if (FirstCommon(step.Reads, other.DeclaredPaths) is { } read)
        {
            return $"reads {FileName(read)}, which {with} changes";
        }

        return FirstCommon(step.DeclaredPaths, other.Reads) is { } changed
            ? $"changes {FileName(changed)}, which {with} reads"
            : null;
    }

    /// <summary>FR-638: every step's status and, for one that isn't started, why. The steps about to start count as running.</summary>
    public static ExecutionProgress Progress(IReadOnlyCollection<StepState> steps, StepStartLimits limits)
    {
        var starts = NextStarts(steps, limits);
        var active = steps.Where(s => s.Status == StepStatus.InProgress || starts.Contains(s.Number)).OrderBy(s => s.Number).ToList();
        return new ExecutionProgress(
            [.. steps.OrderBy(s => s.Number).Select(s => new StepProgress(s.Number, s.Status, active.Contains(s) ? null : WaitOf(s, steps, active, limits)))],
            [.. steps.Where(s => s.Status == StepStatus.InProgress).Select(s => s.Number).Order()]);
    }

    private static StepWait? WaitOf(StepState step, IReadOnlyCollection<StepState> steps, List<StepState> active, StepStartLimits limits)
    {
        if (step.Status is not (StepStatus.Pending or StepStatus.Rejected))
        {
            return null;
        }

        if (OpenDependencies(step, steps) is { Count: > 0 } open)
        {
            return new StepWait(StepWaitKind.Dependencies, open, $"depends on {StepList(open)}");
        }

        var blocked = steps.Where(s => s.Status == StepStatus.Blocked).Select(s => s.Number).Order().ToList();
        if (blocked.Count > 0)
        {
            return new StepWait(StepWaitKind.BlockedStep, blocked, $"{StepList(blocked)} {(blocked.Count == 1 ? "is" : "are")} blocked");
        }

        if (limits.HeldBy.Count > 0)
        {
            return new StepWait(StepWaitKind.OnHold, limits.HeldBy, $"execution stopped because {StepList(limits.HeldBy)} failed; start it again to go on");
        }

        if (limits.RateLimited)
        {
            return new StepWait(StepWaitKind.RateLimit, [], "the provider's rate limit has been reached");
        }

        var oneAtATime = limits.MaxParallelSteps == 1 || RunsOneAtATime(steps);
        if (!oneAtATime && NextAlone(steps) is { } alone && alone.Number != step.Number)
        {
            return new StepWait(StepWaitKind.Clash, [alone.Number], Clash(step with { JoinFailures = 0 }, alone)!);
        }

        if (!oneAtATime && active.Select(a => (a.Number, Reason: Clash(step, a))).FirstOrDefault(c => c.Reason is not null) is { Reason: { } reason } clash)
        {
            return new StepWait(StepWaitKind.Clash, [clash.Number], reason);
        }

        if (!oneAtATime && limits.LowDiskSpace && active.Count < limits.MaxParallelSteps)
        {
            return new StepWait(StepWaitKind.DiskSpace, [.. active.Select(a => a.Number)], "less than 1 GB of disk space is free, so steps run one at a time");
        }

        IReadOnlyList<int> running = [.. active.Select(a => a.Number)];
        return new StepWait(StepWaitKind.Limit, running, oneAtATime
            ? $"steps run one at a time, and {StepList(running)} {(running.Count == 1 ? "comes" : "come")} first"
            : $"at most {Number(limits.MaxParallelSteps)} steps run at once");
    }

    private static List<int> OpenDependencies(StepState step, IReadOnlyCollection<StepState> steps) =>
        [.. step.Dependencies.Where(d => !steps.Any(s => s.Number == d && s.Status == StepStatus.Completed)).Order()];

    private static string? FirstCommon(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        var other = right.Select(PathRules.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return left.Select(PathRules.Normalize).FirstOrDefault(other.Contains);
    }

    private static string FileName(string path) => path.Split('/')[^1];

    private static string StepList(IReadOnlyList<int> numbers) => numbers.Count == 1
        ? $"step {Number(numbers[0])}"
        : $"steps {string.Join(", ", numbers.Take(numbers.Count - 1).Select(Number))} and {Number(numbers[^1])}";

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
}
