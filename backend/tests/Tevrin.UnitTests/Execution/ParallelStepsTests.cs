using Tevrin.Domain.Execution;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-636, FR-637 and FR-638 rules, §4.137: starts, clashes, waits and joins.</summary>
public class ParallelStepsTests
{
    private static StepState Step(int number, StepStatus status, int[] dependencies, params string[] files) =>
        new(number, status, dependencies, files) { UsesPlanFields = true };

    private static StepState Pending(int number, int[] dependencies, params string[] files) => Step(number, StepStatus.Pending, dependencies, files);

    private static StepState Running(int number, params string[] files) => Step(number, StepStatus.InProgress, [], files);

    private static StepStartLimits AtMost(int steps) => new(steps);

    /// <summary>§4.137's example: 2, 3 and 4 depend on 1; 3 and 4 change App.tsx; 5 depends on 2, 3 and 4.</summary>
    private static List<StepState> Example() =>
    [
        Pending(1, [], "src/base.ts"),
        Pending(2, [1], "src/two.ts"),
        Pending(3, [1], "src/App.tsx"),
        Pending(4, [1], "src/App.tsx"),
        Pending(5, [2, 3, 4], "src/five.ts"),
    ];

    private static void Set(List<StepState> steps, StepStatus status, params int[] numbers)
    {
        foreach (var number in numbers)
        {
            var i = steps.FindIndex(s => s.Number == number);
            steps[i] = steps[i] with { Status = status };
        }
    }

    private static int[] Start(List<StepState> steps, int setting)
    {
        int[] starts = [.. ParallelSteps.NextStarts(steps, AtMost(setting))];
        Set(steps, StepStatus.InProgress, starts);
        return starts;
    }

    [Fact]
    public void FR636_The_example_runs_1_2_3_4_5_one_at_a_time()
    {
        var steps = Example();
        for (var expected = 1; expected <= 5; expected++)
        {
            Assert.Equal([expected], Start(steps, 1));
            Assert.Empty(Start(steps, 1));
            Set(steps, StepStatus.Completed, expected);
        }

        Assert.Empty(Start(steps, 1));
    }

    [Fact]
    public void FR636_The_example_runs_2_and_3_together_with_three_at_once()
    {
        var steps = Example();
        Assert.Equal([1], Start(steps, 3));
        Assert.Empty(Start(steps, 3));

        Set(steps, StepStatus.Completed, 1);
        Assert.Equal([2, 3], Start(steps, 3));
        var progress = ParallelSteps.Progress(steps, AtMost(3));
        Assert.Equal([2, 3], progress.RunningStepNumbers);
        Assert.Equal(2, progress.CurrentStepNumber);
        var wait = progress.Steps.Single(s => s.Number == 4).Wait!;
        Assert.Equal((StepWaitKind.Clash, "shares App.tsx with step 3"), (wait.Kind, wait.Reason));
        Assert.Equal([3], wait.Steps);

        Set(steps, StepStatus.Completed, 3);
        Assert.Equal([4], Start(steps, 3));
        Set(steps, StepStatus.Completed, 4);
        Assert.Empty(Start(steps, 3));
        Set(steps, StepStatus.Completed, 2);
        Assert.Equal([5], Start(steps, 3));
    }

    [Fact]
    public void FR636_Every_clash_has_its_reason()
    {
        var step = Pending(4, [], "src/a.ts");
        var other = Running(3, "src/b.ts");

        Assert.Null(ParallelSteps.Clash(step, other));
        Assert.Equal("shares B.ts with step 3", ParallelSteps.Clash(step with { DeclaredPaths = ["src/B.ts"] }, other));
        Assert.Equal(
            "shares lockfile (web/package-lock.json) with step 3",
            ParallelSteps.Clash(step with { Shared = ["lockfile"] }, other with { Shared = ["lockfile (web/package-lock.json)"] }));
        Assert.Equal("reads b.ts, which step 3 changes", ParallelSteps.Clash(step with { Reads = ["src/b.ts"] }, other));
        Assert.Equal("changes a.ts, which step 3 reads", ParallelSteps.Clash(step, other with { Reads = ["src/a.ts"] }));
        Assert.Equal("names no files, so it can't run beside step 3", ParallelSteps.Clash(step with { DeclaredPaths = [] }, other));
        Assert.Equal("step 3 names no files, so nothing can run beside it", ParallelSteps.Clash(step, other with { DeclaredPaths = [] }));
        Assert.Equal("runs alone, after step 3, because its change twice didn't fit the branch", ParallelSteps.Clash(step with { JoinFailures = 2 }, other));
        Assert.Equal("step 3 runs alone, because its change twice didn't fit the branch", ParallelSteps.Clash(step, other with { JoinFailures = 2 }));
    }

    [Fact]
    public void FR636_Two_steps_reading_one_file_do_not_clash() =>
        Assert.Null(ParallelSteps.Clash(Pending(1, [], "a.ts") with { Reads = ["r.ts"] }, Pending(2, [], "b.ts") with { Reads = ["r.ts"] }));

    [Fact]
    public void FR636_A_rejected_step_starts_before_pending_ones() =>
        Assert.Equal(
            [3, 1],
            ParallelSteps.NextStarts([Pending(1, [], "a.ts"), Pending(2, [], "b.ts"), Step(3, StepStatus.Rejected, [], "c.ts")], AtMost(2)));

    [Fact]
    public void FR636_A_blocked_step_stops_new_starts_and_running_ones_go_on()
    {
        StepState[] steps = [Step(1, StepStatus.Blocked, [], "a.ts"), Running(2, "b.ts"), Pending(3, [], "c.ts"), Pending(4, [1], "d.ts")];

        Assert.Empty(ParallelSteps.NextStarts(steps, AtMost(3)));
        Assert.Empty(ParallelSteps.NextStarts([steps[0], steps[2]], AtMost(1)));
        var progress = ParallelSteps.Progress(steps, AtMost(3));
        Assert.Equal([2], progress.RunningStepNumbers);
        Assert.Equal("step 1 is blocked", progress.Steps[2].Wait!.Reason);
        Assert.Equal("depends on step 1", progress.Steps[3].Wait!.Reason);
        Assert.Null(progress.Steps[0].Wait);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void FR636_A_rate_limit_stops_new_starts(int setting)
    {
        StepState[] steps = [Pending(1, [], "a.ts")];

        Assert.Empty(ParallelSteps.NextStarts(steps, new StepStartLimits(setting, RateLimited: true)));
        Assert.Equal(StepWaitKind.RateLimit, ParallelSteps.Progress(steps, new StepStartLimits(setting, RateLimited: true)).Steps[0].Wait!.Kind);
    }

    [Fact]
    public void FR636_No_more_steps_start_than_the_setting_even_after_it_is_lowered()
    {
        StepState[] steps = [Running(1, "a.ts"), Running(2, "b.ts"), Running(3, "c.ts"), Pending(4, [], "d.ts")];

        Assert.All([1, 2, 3], n => Assert.Empty(ParallelSteps.NextStarts(steps, AtMost(n))));
        Assert.Equal("at most 3 steps run at once", ParallelSteps.Progress(steps, AtMost(3)).Steps[3].Wait!.Reason);
        Assert.Equal("steps run one at a time, and steps 1, 2 and 3 come first", ParallelSteps.Progress(steps, AtMost(1)).Steps[3].Wait!.Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void FR636_A_setting_outside_1_to_3_is_refused(int setting) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ParallelSteps.NextStarts([], AtMost(setting)));

    [Fact]
    public void FR635_An_older_plan_runs_one_step_at_a_time_whatever_the_setting()
    {
        List<StepState> steps = [.. new[] { Pending(1, [], "a.ts"), Pending(2, [], "b.ts") }.Select(s => s with { UsesPlanFields = false })];

        Assert.Equal([1], ParallelSteps.NextStarts(steps, AtMost(3)));
        steps[1] = steps[1] with { UsesPlanFields = true };
        Assert.Equal([1, 2], ParallelSteps.NextStarts(steps, AtMost(3)));
    }

    [Fact]
    public void FR635_Build_fix_steps_without_the_fields_run_one_at_a_time_after_a_new_plan()
    {
        StepState Fix(int number, string file) => Pending(number, [], file) with { Origin = StepOrigin.BuildFix, UsesPlanFields = false };

        Assert.Equal([2], ParallelSteps.NextStarts([Step(1, StepStatus.Completed, [], "a.ts"), Fix(2, "b.ts"), Fix(3, "c.ts")], AtMost(3)));
    }

    /// <summary>Random plans in random states, blocked ones included (those start nothing today either: ExecutionRules.HasWork).</summary>
    [Fact]
    public void FR636_One_at_a_time_picks_exactly_what_NextStep_picks()
    {
        var random = new Random(636);
        for (var round = 0; round < 5_000; round++)
        {
            var steps = RandomPlan(random, () => (StepStatus)random.Next(6));
            var expected = ExecutionRules.HasWork(steps) && StepRules.NextStep(steps) is { } next ? new[] { next } : [];

            Assert.Equal(expected, ParallelSteps.NextStarts(steps, AtMost(1)));
            Assert.Equal(expected, ParallelSteps.NextStarts([.. steps.Select(s => s with { UsesPlanFields = false })], AtMost(3)));
        }
    }

    [Fact]
    public void FR636_Any_plan_finishes_without_clashing_steps_running_together()
    {
        var random = new Random(637);
        for (var round = 0; round < 500; round++)
        {
            var steps = RandomPlan(random, () => StepStatus.Pending);
            while (steps.Any(s => s.Status != StepStatus.Completed))
            {
                Start(steps, 3);
                var running = steps.Where(s => s.Status == StepStatus.InProgress).ToList();
                Assert.InRange(running.Count, 1, 3);
                Assert.All(running, a => Assert.All(running, b => Assert.True(a == b || ParallelSteps.Clash(a, b) is null)));
                Set(steps, random.Next(4) == 0 ? StepStatus.Rejected : StepStatus.Completed, running[random.Next(running.Count)].Number);
            }
        }
    }

    private static List<StepState> RandomPlan(Random random, Func<StepStatus> status) =>
    [
        .. Enumerable.Range(1, random.Next(1, 9)).Select(n => Step(
            n,
            status(),
            [.. Enumerable.Range(1, n - 1).Where(_ => random.Next(3) == 0)],
            [.. Enumerable.Range(0, random.Next(3)).Select(_ => $"f{random.Next(8)}.ts")]) with
        {
            Reads = random.Next(3) == 0 ? [$"f{random.Next(8)}.ts"] : [],
            JoinFailures = random.Next(5) == 0 ? 2 : 0,
        }),
    ];

    [Fact]
    public void FR637_A_change_that_applies_completes_the_step() =>
        Assert.Equal(new StepJoinOutcome(StepJoinAction.Complete, StepStatus.Completed, 2, 0, false), StepJoinRules.AfterJoin(applied: true, 2, 1));

    [Theory]
    [InlineData(0, StepJoinAction.RunAgain)]
    [InlineData(1, StepJoinAction.RunAlone)]
    public void FR637_A_failed_join_runs_the_step_again_without_using_a_retry(int failuresBefore, StepJoinAction action)
    {
        for (var attempt = 1; attempt <= StepRules.LastAttempt; attempt++)
        {
            var outcome = StepJoinRules.AfterJoin(applied: false, attempt, failuresBefore);
            var again = StepRules.BeginAttempt(outcome.Status, outcome.Attempt).Value;

            Assert.Equal((action, failuresBefore + 1, true), (outcome.Action, outcome.JoinFailures, outcome.StartClean));
            Assert.Equal(new StepAttemptStart(attempt, NewAttempt: true), again);
            Assert.Equal(StepStartPoint.Clean, StepRules.StartPoint(again, hasCheckpoint: false));
            Assert.Equal(action == StepJoinAction.RunAlone, Pending(1, []) with { JoinFailures = outcome.JoinFailures } is { RunsAlone: true });
        }
    }

    [Theory]
    [InlineData(1, StepStatus.Rejected)]
    [InlineData(4, StepStatus.Blocked)]
    public void FR637_A_step_that_does_not_fit_even_alone_is_rejected(int attempt, StepStatus status)
    {
        var outcome = StepJoinRules.AfterJoin(applied: false, attempt, joinFailures: 2);

        Assert.Equal((StepJoinAction.Reject, status, attempt), (outcome.Action, outcome.Status, outcome.Attempt));
    }

    [Fact]
    public void FR637_A_step_that_runs_alone_holds_nothing_before_its_dependencies_are_complete()
    {
        var alone = Pending(3, [2], "c.ts") with { JoinFailures = 2 };

        Assert.Equal([1, 2], ParallelSteps.NextStarts([Pending(1, [], "a.ts"), Pending(2, [], "b.ts"), alone], AtMost(3)));
    }

    [Fact]
    public void FR636_A_step_without_files_does_not_hold_other_steps() =>
        Assert.Equal([3], ParallelSteps.NextStarts([Running(1, "a.ts"), Pending(2, []), Pending(3, [], "c.ts")], AtMost(3)));

    [Theory]
    [InlineData(StepStatus.Pending, 0, false)]
    [InlineData(StepStatus.Pending, 1, true)]
    [InlineData(StepStatus.Rejected, 0, true)]
    [InlineData(StepStatus.Blocked, 3, true)]
    [InlineData(StepStatus.Completed, 1, false)]
    [InlineData(StepStatus.Invalidated, 1, false)]
    public void FR637_A_rollback_requeues_a_pending_step_a_failed_join_left(StepStatus status, int joinFailures, bool requeued) =>
        Assert.Equal(requeued, StepRules.RequeueOnRollback(status, joinFailures));

    [Fact]
    public void FR636_FR638_With_too_little_disk_space_steps_run_one_at_a_time()
    {
        var limits = AtMost(3) with { LowDiskSpace = true };
        StepState[] steps = [Pending(1, [], "a.ts"), Pending(2, [], "b.ts"), Pending(3, [], "a.ts")];

        Assert.Equal([1], ParallelSteps.NextStarts(steps, limits));
        steps[0] = steps[0] with { Status = StepStatus.InProgress };
        Assert.Empty(ParallelSteps.NextStarts(steps, limits));
        var waits = ParallelSteps.Progress(steps, limits).Steps;
        Assert.Equal((StepWaitKind.DiskSpace, "less than 1 GB of disk space is free, so steps run one at a time"), (waits[1].Wait!.Kind, waits[1].Wait!.Reason));
        Assert.Equal([1], waits[1].Wait!.Steps);
        Assert.Equal(StepWaitKind.Clash, waits[2].Wait!.Kind); // more space wouldn't help it
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(1024L * 1024 * 1024, false)]
    [InlineData((1024L * 1024 * 1024) - 1, true)]
    [InlineData(0L, true)]
    public void FR636_Less_than_1_GB_free_is_too_little_and_unknown_is_not(long? free, bool low) =>
        Assert.Equal(low, ParallelSteps.IsLowDiskSpace(free));

    [Fact]
    public void FR638_After_a_job_failed_for_good_the_other_steps_say_that_execution_stopped()
    {
        var limits = AtMost(3) with { HeldBy = [1] };
        StepState[] steps = [Step(1, StepStatus.Rejected, [], "a.ts"), Running(2, "b.ts"), Pending(3, [], "c.ts"), Pending(4, [1], "d.ts")];

        Assert.Empty(ParallelSteps.NextStarts(steps, limits));
        var waits = ParallelSteps.Progress(steps, limits).Steps;
        Assert.Equal((StepWaitKind.OnHold, "execution stopped because step 1 failed; start it again to go on"), (waits[2].Wait!.Kind, waits[2].Wait!.Reason));
        Assert.Equal([1], waits[2].Wait!.Steps);
        Assert.Equal(StepWaitKind.OnHold, waits[0].Wait!.Kind);
        Assert.Null(waits[1].Wait);
        Assert.Equal(StepWaitKind.Dependencies, waits[3].Wait!.Kind);
    }

    [Fact]
    public void FR637_A_step_that_runs_alone_waits_for_the_others_and_holds_new_ones()
    {
        var alone = Pending(2, [], "b.ts") with { JoinFailures = 2 };

        StepState[] steps = [Running(1, "a.ts"), alone, Pending(3, [], "c.ts"), Step(4, StepStatus.Rejected, [], "d.ts")];
        Assert.Empty(ParallelSteps.NextStarts(steps, AtMost(3)));
        var progress = ParallelSteps.Progress(steps, AtMost(3)).Steps;
        Assert.Equal("runs alone, after step 1, because its change twice didn't fit the branch", progress[1].Wait!.Reason);
        Assert.Equal("step 2 runs alone, because its change twice didn't fit the branch", progress[2].Wait!.Reason);
        Assert.Equal([2], progress[3].Wait!.Steps);

        steps[0] = steps[0] with { Status = StepStatus.Completed };
        Assert.Equal([2], ParallelSteps.NextStarts(steps, AtMost(3)));
        steps[1] = steps[1] with { Status = StepStatus.Completed };
        Assert.Equal([4, 3], ParallelSteps.NextStarts(steps, AtMost(3)));
        Assert.Equal([2], ParallelSteps.NextStarts([alone, Pending(3, [], "c.ts")], AtMost(3)));
    }
}
