using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Domain.Execution;
using Tevrin.Engine.Domain.Artifacts;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-630–FR-633, §4.136: limits, continuations, start points and deleted files.</summary>
public class LimitAndContinuationRulesTests
{
    // ---------- FR-631 ----------

    [Fact]
    public void FR631_The_default_limits()
    {
        Assert.Equal(new AgentLimits(80, 60, 819_200, 2), AgentLimits.Execution);
        Assert.Equal(new AgentLimits(50, 40, 512_000, 0), AgentLimits.Other);
    }

    [Theory]
    [InlineData(39, false)]
    [InlineData(40, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void FR631_An_owner_may_set_40_to_200_calls(int calls, bool allowed)
    {
        Assert.Equal(allowed, AgentLimits.IsOwnerToolCalls(calls));
        if (allowed)
        {
            Assert.Equal(AgentLimits.Execution with { MaxToolCalls = calls }, AgentLimits.Execution.WithOwnerToolCalls(calls));
        }
        else
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => AgentLimits.Execution.WithOwnerToolCalls(calls));
        }
    }

    [Fact]
    public void FR631_Without_an_owner_setting_the_default_stays() =>
        Assert.Same(AgentLimits.Execution, AgentLimits.Execution.WithOwnerToolCalls(null));

    [Theory]
    [InlineData(68, "[12 of 80 calls left]")]
    [InlineData(69, "[11 of 80 calls left]")]
    [InlineData(70, "[10 of 80 calls left] finish or leave a hand-off")]
    [InlineData(80, "[0 of 80 calls left] finish or leave a hand-off")]
    [InlineData(81, "[0 of 80 calls left] finish or leave a hand-off")]
    public void FR631_A_tool_result_ends_with_the_calls_left(int used, string expected) =>
        Assert.Equal(expected, AgentLimits.Execution.LeftLine(used));

    [Fact]
    public void FR631_An_agent_without_continuations_is_told_to_finish_soon() =>
        Assert.Equal("[10 of 50 calls left] finish soon", AgentLimits.Other.LeftLine(40));

    [Theory]
    [InlineData(79, 59, 819_199, null)]
    [InlineData(80, 5, 0, AgentLimitReached.ToolCalls)]
    [InlineData(5, 60, 0, AgentLimitReached.Turns)]
    [InlineData(5, 5, 819_200, AgentLimitReached.ToolOutput)]
    public void FR631_Each_limit_is_reached_on_its_own(int calls, int turns, long bytes, AgentLimitReached? expected) =>
        Assert.Equal(expected, AgentLimits.Execution.Reached(calls, turns, bytes));

    // ---------- FR-632 ----------

    [Theory]
    [InlineData(ConversationEnd.Finished, 0, ConversationNext.Guardian, 0)]
    [InlineData(ConversationEnd.Finished, 2, ConversationNext.Guardian, 2)]
    [InlineData(ConversationEnd.LimitReached, 0, ConversationNext.Continue, 1)]
    [InlineData(ConversationEnd.LimitReached, 1, ConversationNext.Continue, 2)]
    [InlineData(ConversationEnd.LimitReached, 2, ConversationNext.Guardian, 2)]
    [InlineData(ConversationEnd.Crashed, 0, ConversationNext.Continue, 0)]
    [InlineData(ConversationEnd.Crashed, 2, ConversationNext.Continue, 2)]
    [InlineData(ConversationEnd.BudgetStop, 1, ConversationNext.Stop, 1)]
    public void FR632_What_follows_a_conversation(ConversationEnd end, int used, ConversationNext next, int after) =>
        Assert.Equal(new ConversationDecision(next, after), ContinuationRules.After(end, used, AgentLimits.Execution.MaxContinuations));

    [Fact]
    public void FR632_A_step_of_95_calls_takes_one_attempt_and_one_continuation()
    {
        var limits = AgentLimits.Execution;
        Assert.Equal(AgentLimitReached.ToolCalls, limits.Reached(80, 40, 0));
        var first = ContinuationRules.After(ConversationEnd.LimitReached, 0, limits.MaxContinuations);
        Assert.Null(limits.Reached(15, 10, 0));
        var second = ContinuationRules.After(ConversationEnd.Finished, first.Continuations, limits.MaxContinuations);

        Assert.Equal(ConversationNext.Continue, first.Next);
        Assert.Equal(new ConversationDecision(ConversationNext.Guardian, 1), second);
    }

    [Fact]
    public void FR632_A_hand_off_is_at_most_4000_characters()
    {
        Assert.Null(ContinuationRules.CapHandOff(null));
        Assert.Null(ContinuationRules.CapHandOff(" \n"));
        Assert.Equal("Done: a", ContinuationRules.CapHandOff(" Done: a\r\n"));
        Assert.Equal(new string('h', 4_000), ContinuationRules.CapHandOff(new string('h', 4_000)));
        Assert.Equal(new string('h', 3_999) + "…", ContinuationRules.CapHandOff(new string('h', 4_001)));
    }

    // ---------- FR-633 ----------

    [Theory]
    [InlineData(1, true, true, StepStartPoint.Clean)]
    [InlineData(2, true, true, StepStartPoint.Checkpoint)]
    [InlineData(3, true, true, StepStartPoint.Checkpoint)]
    [InlineData(4, true, true, StepStartPoint.Clean)]
    [InlineData(2, true, false, StepStartPoint.Clean)]
    [InlineData(1, false, true, StepStartPoint.Checkpoint)]
    [InlineData(4, false, true, StepStartPoint.Checkpoint)]
    [InlineData(1, false, false, StepStartPoint.Clean)]
    public void FR633_FR632_What_an_attempt_starts_from(int attempt, bool isNew, bool hasCheckpoint, StepStartPoint expected) =>
        Assert.Equal(expected, StepRules.StartPoint(new StepAttemptStart(attempt, isNew), hasCheckpoint));

    [Fact]
    public void FR633_The_last_attempt_is_the_one_whose_rejection_blocks_the_step()
    {
        Assert.True(StepRules.OnRejected(StepRules.LastAttempt).Escalate);
        Assert.False(StepRules.OnRejected(StepRules.LastAttempt - 1).Escalate);
    }

    [Fact]
    public void FR633_Feedback_says_whether_the_rejected_edits_are_still_there()
    {
        GuardianViolation[] violations = [new(GuardianCheck.PlanAlignment, "X", ViolationSeverity.Error, "Wrong file.")];

        Assert.Contains("still in the files", CodeGeneration.RetryFeedback(violations, StepStartPoint.Checkpoint)!, StringComparison.Ordinal);
        var clean = CodeGeneration.RetryFeedback(violations, StepStartPoint.Clean)!;
        Assert.Contains("were removed", clean, StringComparison.Ordinal);
        Assert.EndsWith("\n- [X] Wrong file.", clean, StringComparison.Ordinal);
        Assert.Null(CodeGeneration.RetryFeedback([], StepStartPoint.Clean));
    }

    // ---------- FR-630: deleted files ----------

    private static GuardianResult Check(ProducedFile file, bool buildFix = false) => ExecutionGuardian.Validate(
        new GuardianInput(2, 2, [new(1, StepStatus.Completed, [], ["src/one.ts"]), new(2, StepStatus.InProgress, [1], ["src/two.test.ts"])], [file], 20)
        {
            BuildFix = buildFix,
            PreviousContent = _ => "test('x')",
        });

    [Fact]
    public void FR630_A_declared_file_may_be_deleted_and_counts_as_changed()
    {
        var result = Check(ProducedFile.Deletion("src/two.test.ts"));

        Assert.True(result.Accepted);
        Assert.Empty(result.Violations);
    }

    [Theory]
    [InlineData("src/one.ts", ErrorCodes.Guardian.ScopeCreep)]
    [InlineData("src/other.ts", ErrorCodes.Guardian.PlanAlignment)]
    [InlineData("yarn.lock", ErrorCodes.Guardian.ProtectedPath)]
    [InlineData(".tevrin/rules.md", ErrorCodes.Guardian.ProtectedPath)]
    [InlineData("../out.ts", ErrorCodes.Guardian.UnsafePath)]
    public void FR630_Deleting_another_file_is_rejected_like_writing_it(string path, string code) =>
        Assert.Contains(Check(ProducedFile.Deletion(path)).Errors, v => v.Code == code && v.Path == path);

    [Fact]
    public void FR630_Deleted_content_is_not_scanned_for_secrets()
    {
        var file = new ProducedFile("src/two.test.ts", "ghp_abcdefghijklmnopqrstuvwxyz0123456789");

        Assert.Contains(Check(file).Errors, v => v.Check == GuardianCheck.SecretScan);
        Assert.True(Check(file with { Deleted = true }).Accepted);
    }

    [Fact]
    public void FR630_A_build_fix_may_not_delete_a_test_file() =>
        Assert.Contains(
            Check(new ProducedFile("src/two.test.ts", "old text", Deleted: true), buildFix: true).Errors,
            v => v.Code == ErrorCodes.Guardian.BuildErrorsSuppressed);

    [Fact]
    public void FR630_The_manifest_lists_a_deleted_file_with_the_hash_of_empty_content()
    {
        var entry = Assert.Single(CodeGeneration.Manifest([new ProducedFile("./a.ts", "old", Deleted: true)], [new("a.ts", FileAction.Modify)]));

        Assert.Equal(("a.ts", FileAction.Modify, ContentHash.Compute(string.Empty)), (entry.Path, entry.Action, entry.ContentHash));
    }
}
