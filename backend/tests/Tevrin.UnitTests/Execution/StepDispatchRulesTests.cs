using Tevrin.Api.Features.Artifacts;
using Tevrin.Api.Features.Execution;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-635, FR-636, §4.137: who starts the next steps, and what the scheduler reads from a stored step.</summary>
public class StepDispatchRulesTests
{
    private static StepState Step(int number, StepStatus status = StepStatus.Pending, params int[] dependencies) =>
        new(number, status, dependencies, [$"src/{number}.js"]) { UsesPlanFields = true };

    private static StepDispatchFacts Facts(IReadOnlyList<StepState> steps, int atOnce = 3, int[]? jobs = null, bool dispatcher = false, bool paused = false, bool hold = false, bool limited = false) =>
        new(steps, jobs ?? [], dispatcher, paused, new StepStartLimits(atOnce, limited), hold ? [1] : null);

    [Fact]
    public void FR636_Ready_steps_each_get_a_job_up_to_the_setting()
    {
        var decision = StepDispatchRules.Decide(Facts([Step(1), Step(2), Step(3)], atOnce: 2));

        Assert.Equal(StepDispatchMode.Parallel, decision.Mode);
        Assert.Equal([1, 2], decision.Starts);
    }

    [Fact]
    public void FR636_A_step_whose_job_is_only_queued_counts_as_running()
    {
        Assert.Equal([3], StepDispatchRules.Decide(Facts([Step(1), Step(2, StepStatus.InProgress), Step(3), Step(4)], jobs: [1, 2])).Starts);
        Assert.Empty(StepDispatchRules.Decide(Facts([Step(1), Step(2, StepStatus.InProgress), Step(3)], atOnce: 2, jobs: [1, 2])).Starts);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void FR636_Nothing_starts_beside_the_job_without_a_step_or_while_paused_or_on_hold(bool dispatcher, bool paused, bool hold)
    {
        Assert.Equal(StepDispatch.Wait, StepDispatchRules.Decide(Facts([Step(1), Step(2)], dispatcher: dispatcher, paused: paused, hold: hold)));
    }

    [Fact]
    public void FR636_With_a_setting_of_1_or_an_older_plan_one_job_does_the_work()
    {
        var older = Step(1) with { UsesPlanFields = false };

        Assert.Equal(StepDispatch.OneAtATime, StepDispatchRules.Decide(Facts([Step(1), Step(2)], atOnce: 1)));
        Assert.Equal(StepDispatch.OneAtATime, StepDispatchRules.Decide(Facts([older])));
        Assert.Equal(StepDispatch.OneAtATime, StepDispatchRules.Decide(Facts([Step(1), Step(2)], atOnce: 1, paused: true)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void FR636_A_new_plan_waits_until_the_steps_of_the_replaced_one_have_ended(int atOnce)
    {
        var facts = Facts([Step(1), Step(2)], atOnce);

        Assert.Equal(StepDispatch.Wait, StepDispatchRules.Decide(facts with { ReplacedPlanActive = true }));
        Assert.NotEqual(StepDispatchMode.Wait, StepDispatchRules.Decide(facts).Mode);
    }

    [Fact]
    public void FR636_After_the_setting_is_lowered_to_1_the_last_step_job_hands_over()
    {
        Assert.Equal(StepDispatch.Wait, StepDispatchRules.Decide(Facts([Step(1, StepStatus.InProgress), Step(2)], atOnce: 1, jobs: [1])));
        Assert.Equal(StepDispatch.OneAtATime, StepDispatchRules.Decide(Facts([Step(1, StepStatus.Completed), Step(2)], atOnce: 1)));
    }

    [Fact]
    public void FR636_A_step_interrupted_in_the_job_without_a_step_and_a_finished_plan_go_to_that_job()
    {
        Assert.Equal(StepDispatch.OneAtATime, StepDispatchRules.Decide(Facts([Step(1, StepStatus.InProgress), Step(2)])));
        Assert.Equal(StepDispatch.OneAtATime, StepDispatchRules.Decide(Facts([Step(1, StepStatus.Completed)])));
    }

    [Fact]
    public void FR636_A_queued_step_asks_again_before_it_starts()
    {
        Assert.True(StepDispatchRules.MayStart(Facts([Step(1), Step(2)], jobs: [2]), 1));
        Assert.True(StepDispatchRules.MayStart(Facts([Step(1), Step(2)], hold: true), 1)); // a retried dead letter
        Assert.False(StepDispatchRules.MayStart(Facts([Step(1), Step(2)], paused: true), 1));
        Assert.False(StepDispatchRules.MayStart(Facts([Step(1), Step(2)], dispatcher: true), 1));
        Assert.False(StepDispatchRules.MayStart(Facts([Step(1), Step(2)], limited: true), 1));
        Assert.False(StepDispatchRules.MayStart(Facts([Step(1), Step(2, StepStatus.Blocked)]), 1));
        Assert.False(StepDispatchRules.MayStart(Facts([Step(1), Step(2)], atOnce: 1, jobs: [2]), 1));
    }

    [Fact]
    public void FR635_A_new_step_keeps_a_field_that_is_missing_apart_from_an_empty_one()
    {
        var plan = new PlanStep(1, "One", "One.", [new("src/a.js", FileAction.Create)], []) { Sections = ["API"], Read = [] };

        var step = PlanSteps.New(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), plan);

        Assert.Equal(["API"], step.Sections!);
        Assert.Empty(step.Reads!);
        Assert.Null(step.Shared);
        Assert.True(ExecutionQueries.ToState(step).UsesPlanFields);
        Assert.False(ExecutionQueries.ToState(PlanSteps.New(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), plan with { Sections = null, Read = null })).UsesPlanFields);
    }

    [Fact]
    public void FR637_The_state_has_the_failed_joins_and_the_origin()
    {
        var step = new ExecutionStep { StepNumber = 4, Title = "Fix", Task = "Fix.", Origin = StepOrigin.BuildFix, JoinFailures = 2, Shared = ["lockfile"] };

        var state = ExecutionQueries.ToState(step);

        Assert.Equal((StepOrigin.BuildFix, true), (state.Origin, state.RunsAlone));
        Assert.Contains("lockfile", state.Shared);
    }
}
