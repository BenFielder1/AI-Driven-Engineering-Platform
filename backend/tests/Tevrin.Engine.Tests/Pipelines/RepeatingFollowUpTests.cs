using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-394, §4.88 (0.9.0, M78): handler follow-up stages and repeating follow-ups (<c>{ stage, every, for }</c>): syntax,
/// validation (<c>DEF_FOLLOWUP_REPEAT</c>, <c>DEF_FOLLOWUP_STAGE</c>), hashing, labels and the check schedule.
/// </summary>
public class RepeatingFollowUpTests
{
    private static string Yaml => FlowFixturePack.Yaml(FlowFixturePack.Recheck);

    private static string Postmortem => FlowFixturePack.Yaml(FlowFixturePack.Postmortem);

    private const string Repeat = "  - { stage: check, every: 1d, for: 3d }";

    private static readonly DateTimeOffset CompletedAt = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private static PipelineDefinition Load(string yaml) => PipelineDefinitionLoader.Parse(yaml).Definition!;

    private static List<(string Code, string Path)> RecheckErrors(string replace) => Errors(Edit(Repeat, replace, Yaml), FlowFixturePack.Catalog);

    private static FollowUpRepeat OneDayForThree => FollowUpRules.Repeat(Assert.Single(Load(Yaml).FollowUps))!;

    // ---- definition ----

    [Fact]
    public void FR394_the_fixture_loads_a_repeating_handler_followup_and_is_valid()
    {
        var followUp = Assert.Single(Load(Yaml).FollowUps);

        Assert.Equal(("check", "1d", "3d", true), (followUp.Stage, followUp.Every, followUp.For, followUp.Repeats));
        Assert.Empty(followUp.After);
        Assert.Empty(Errors(Yaml, FlowFixturePack.Catalog));
        Assert.Equal(new FollowUpRepeat(TimeSpan.FromDays(1), TimeSpan.FromDays(3), 3), OneDayForThree);
    }

    [Fact]
    public void FR394_a_one_off_handler_followup_stage_with_an_output_is_valid() =>
        Assert.Empty(RecheckErrors("  - { stage: check, after: [1d, 7d] }"));

    [Fact]
    public void FR394_a_handler_followup_stage_without_an_output_is_DEF_FOLLOWUP_STAGE() =>
        Assert.Contains(
            (DefinitionErrorCodes.FollowUpStage, "followups[0].stage"),
            Errors(Edit("    inputs: [forecast]\n    output: resolution\n", "    inputs: [forecast]\n", Yaml), FlowFixturePack.Catalog));

    [Fact]
    public void FR394_an_agent_stage_in_a_repeating_followup_is_DEF_FOLLOWUP_REPEAT_at_every() =>
        Assert.Equal(
            [(DefinitionErrorCodes.FollowUpRepeat, "followups[0].every")],
            Errors(Edit("  - { stage: grade, after: [1d, 5d, 20d] }", "  - { stage: grade, every: 1d, for: 20d }", Postmortem), FlowFixturePack.Catalog));

    [Fact]
    public void FR394_both_after_and_every_is_DEF_FOLLOWUP_REPEAT() =>
        Assert.Equal([(DefinitionErrorCodes.FollowUpRepeat, "followups[0].every")], RecheckErrors("  - { stage: check, after: [1d], every: 1d, for: 3d }"));

    [Theory]
    [InlineData("every: 1d", "followups[0].for")]
    [InlineData("for: 3d", "followups[0].every")]
    public void FR394_every_and_for_need_each_other(string only, string path) =>
        Assert.Equal([(DefinitionErrorCodes.FollowUpRepeat, path)], RecheckErrors($"  - {{ stage: check, {only} }}"));

    [Theory]
    [InlineData("30m", "3d", "followups[0].every")]
    [InlineData("59m", "3d", "followups[0].every")]
    [InlineData("0h", "3d", "followups[0].every")]
    [InlineData("soon", "3d", "followups[0].every")]
    [InlineData("1d", "12h", "followups[0].for")]
    [InlineData("1d", "401d", "followups[0].for")]
    [InlineData("1d", "never", "followups[0].for")]
    public void FR394_bad_durations_are_DEF_FOLLOWUP_REPEAT(string every, string length, string path) =>
        Assert.Contains((DefinitionErrorCodes.FollowUpRepeat, path), RecheckErrors($"  - {{ stage: check, every: {every}, for: {length} }}"));

    [Theory]
    [InlineData("1h", "1h")]
    [InlineData("60m", "2h")]
    [InlineData("1d", "400d")]
    [InlineData("7d", "7d")]
    public void FR394_durations_at_the_limits_are_valid(string every, string length) =>
        Assert.Empty(RecheckErrors($"  - {{ stage: check, every: {every}, for: {length} }}"));

    [Fact]
    public void FR394_DEF_FOLLOWUP_REPEAT_is_in_the_code_table() => Assert.Contains("DEF_FOLLOWUP_REPEAT", DefinitionErrorCodes.All);

    [Fact]
    public void FR394_neither_after_nor_every_is_still_a_parse_error_at_after() =>
        Assert.Contains((DefinitionErrorCodes.Parse, "followups[0].after"), RecheckErrors("  - { stage: check }"));

    // ---- hash ----

    [Fact]
    public void FR394_a_repeat_is_hashed_with_every_and_for_and_no_after()
    {
        var json = DefinitionHash.CanonicalJson(Load(Yaml));

        Assert.Contains("\"followups\":[{\"every\":\"1d\",\"for\":\"3d\",\"stage\":\"check\"}]", json, StringComparison.Ordinal);
        Assert.NotEqual(DefinitionHash.Compute(Load(Yaml)), DefinitionHash.Compute(Load(Edit(Repeat, "  - { stage: check, every: 1d, for: 4d }", Yaml))));
    }

    [Fact]
    public void FR394_a_one_off_followup_hashes_as_before() =>
        Assert.Equal(EngineAdditionsHashTests.PostmortemHash, DefinitionHash.Compute(Load(Postmortem)));

    // ---- labels ----

    [Fact]
    public void FR394_check_labels_are_followup_every_hash_n()
    {
        Assert.Equal("followup:1d#1", FollowUpRules.CheckLabel("1d", 1));
        Assert.Equal(("1d", 3), FollowUpRules.ReadCheckLabel("followup:1d#3"));
        Assert.Null(FollowUpRules.ReadCheckLabel("followup:1d"));
        Assert.Null(FollowUpRules.ReadCheckLabel("followup:1d#0"));
        Assert.Null(FollowUpRules.ReadCheckLabel("followup:1d#"));
        Assert.Null(FollowUpRules.ReadCheckLabel("followup:#2"));
        Assert.Null(FollowUpRules.ReadCheckLabel("followup:1w#2"));
        Assert.Null(FollowUpRules.ReadCheckLabel("v1"));
        Assert.True(FollowUpRules.IsLabel("followup:1d#2"));
    }

    [Fact]
    public void FR394_only_checks_up_to_the_last_are_declared()
    {
        var definition = Load(Yaml);

        Assert.True(FollowUpRules.IsDeclared(definition, "check", "followup:1d#1"));
        Assert.True(FollowUpRules.IsDeclared(definition, "check", "followup:1d#3"));
        Assert.False(FollowUpRules.IsDeclared(definition, "check", "followup:1d#4"));
        Assert.False(FollowUpRules.IsDeclared(definition, "check", "followup:2d#1"));
        Assert.False(FollowUpRules.IsDeclared(definition, "check", "followup:1d"));
        Assert.False(FollowUpRules.IsDeclared(definition, "forecast", "followup:1d#1"));
    }

    // ---- schedule (§4.88) ----

    [Fact]
    public void FR394_completing_the_run_schedules_check_1_one_interval_later() =>
        Assert.Equal(
            [new ScheduledFollowUp("check", "followup:1d#1", CompletedAt.AddDays(1))],
            FollowUpRules.Schedule(Load(Yaml), CompletedAt));

    [Theory]
    [InlineData("1d", "3d", 3)]
    [InlineData("1d", "400d", 400)]
    [InlineData("7d", "30d", 4)]
    [InlineData("12h", "1d", 2)]
    [InlineData("1h", "1h", 1)]
    public void FR394_the_last_check_is_the_largest_n_with_n_times_every_within_for(string every, string length, int last) =>
        Assert.Equal(last, FollowUpRules.LastCheck(FollowUpRules.ParseDuration(every)!.Value, FollowUpRules.ParseDuration(length)!.Value));

    [Fact]
    public void FR394_the_section_3_5_example_waiting_twice_then_completed_runs_on_days_1_2_and_3_and_queues_nothing_after()
    {
        var repeat = OneDayForThree;
        var labels = new List<string>();
        var check = 1;
        var due = FollowUpRules.Schedule(Load(Yaml), CompletedAt).Single().DueAt;
        var outcomes = new[] { StageHandlerOutcome.Waiting, StageHandlerOutcome.Waiting, StageHandlerOutcome.Completed };
        var ranAt = new List<DateTimeOffset>();
        FollowUpCheckStep? step = null;
        foreach (var result in outcomes)
        {
            labels.Add(FollowUpRules.CheckLabel("1d", check));
            ranAt.Add(due);
            step = FollowUpRules.AfterCheck(repeat, check, result, 0, CompletedAt, due);
            if (step.NextCheck is not { } next)
            {
                break;
            }

            (check, due) = (next, step.NextDueAt!.Value);
        }

        Assert.Equal(["followup:1d#1", "followup:1d#2", "followup:1d#3"], labels);
        Assert.Equal([CompletedAt.AddDays(1), CompletedAt.AddDays(2), CompletedAt.AddDays(3)], ranAt);
        Assert.Equal(new FollowUpCheckStep(FollowUpRules.CompletedOutcome, null, null), step);
    }

    [Fact]
    public void FR394_always_waiting_makes_the_third_check_the_last_and_it_records_followup_expired()
    {
        var repeat = OneDayForThree;

        var first = FollowUpRules.AfterCheck(repeat, 1, StageHandlerOutcome.Waiting, 0, CompletedAt, CompletedAt.AddDays(1));
        var second = FollowUpRules.AfterCheck(repeat, 2, StageHandlerOutcome.Waiting, 0, CompletedAt, CompletedAt.AddDays(2));
        var third = FollowUpRules.AfterCheck(repeat, 3, StageHandlerOutcome.Waiting, 0, CompletedAt, CompletedAt.AddDays(3));

        Assert.Equal(new FollowUpCheckStep("waiting", 2, CompletedAt.AddDays(2)), first);
        Assert.Equal(new FollowUpCheckStep("waiting", 3, CompletedAt.AddDays(3)), second);
        Assert.Equal(new FollowUpCheckStep("followup_expired", null, null), third);
    }

    [Fact]
    public void FR394_due_times_count_from_completed_at_so_a_late_check_does_not_drift_them()
    {
        // Check 1 ran 5 hours late: check 2 is still due at completed_at + 2 days.
        var step = FollowUpRules.AfterCheck(OneDayForThree, 1, StageHandlerOutcome.Waiting, 0, CompletedAt, CompletedAt.AddDays(1).AddHours(5));

        Assert.Equal(new FollowUpCheckStep("waiting", 2, CompletedAt.AddDays(2)), step);
    }

    [Fact]
    public void FR394_a_missed_check_runs_once_and_later_due_times_do_not_change()
    {
        // The worker was down from day 1 to day 2.5: check 1 runs once at day 2.5 (standing for check 2), and check 3 is
        // still due at day 3.
        var step = FollowUpRules.AfterCheck(OneDayForThree, 1, StageHandlerOutcome.Waiting, 0, CompletedAt, CompletedAt.AddDays(2.5));

        Assert.Equal(new FollowUpCheckStep("waiting", 3, CompletedAt.AddDays(3)), step);
    }

    [Fact]
    public void FR394_a_failed_check_keeps_the_next_check_due()
    {
        var step = FollowUpRules.AfterCheck(OneDayForThree, 1, StageHandlerOutcome.Failed, 0, CompletedAt, CompletedAt.AddDays(1));

        Assert.Equal(new FollowUpCheckStep("failed", 2, CompletedAt.AddDays(2)), step);
    }

    [Fact]
    public void FR394_three_consecutive_failures_stop_it_with_followup_failed()
    {
        var repeat = FollowUpRules.Repeat(new FollowUpDefinition("check", []) { Every = "1d", For = "10d" })!;

        Assert.Equal("failed", FollowUpRules.AfterCheck(repeat, 2, StageHandlerOutcome.Failed, 1, CompletedAt, CompletedAt.AddDays(2)).Outcome);
        Assert.Equal(
            new FollowUpCheckStep("followup_failed", null, null),
            FollowUpRules.AfterCheck(repeat, 3, StageHandlerOutcome.Failed, 2, CompletedAt, CompletedAt.AddDays(3)));
    }

    [Fact]
    public void FR394_only_failures_in_a_row_before_the_check_count()
    {
        Assert.Equal(0, FollowUpRules.ConsecutiveFailures([]));
        Assert.Equal(2, FollowUpRules.ConsecutiveFailures([(3, "failed"), (1, "waiting"), (2, "failed")]));
        Assert.Equal(0, FollowUpRules.ConsecutiveFailures([(1, "failed"), (2, "waiting")]));
    }

    [Fact]
    public void FR394_a_check_after_two_failures_that_waits_resets_the_run_of_failures()
    {
        var repeat = FollowUpRules.Repeat(new FollowUpDefinition("check", []) { Every = "1d", For = "10d" })!;

        var step = FollowUpRules.AfterCheck(repeat, 3, StageHandlerOutcome.Waiting, 2, CompletedAt, CompletedAt.AddDays(3));

        Assert.Equal(new FollowUpCheckStep("waiting", 4, CompletedAt.AddDays(4)), step);
        Assert.Equal(0, FollowUpRules.ConsecutiveFailures([(1, "failed"), (2, "failed"), (3, "waiting")]));
    }
}
