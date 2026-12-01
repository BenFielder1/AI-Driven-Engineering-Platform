using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-394, §4.88 (0.9.0, M78, read model): where a repeating follow-up stands, from its stored checks: the next check and
/// its due time while one is pending, nothing while a check runs, and the end state once it has stopped. The §4.88
/// example: completed 2026-12-01 10:00Z, <c>every: 1d</c>, <c>for: 3d</c>.
/// </summary>
public class FollowUpProgressTests
{
    private static readonly DateTimeOffset CompletedAt = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static readonly FollowUpRepeat Repeat = new(TimeSpan.FromDays(1), TimeSpan.FromDays(3), 3);

    private static FollowUpProgress Progress(params FollowUpCheckRecord[] checks) =>
        FollowUpRules.Progress(Repeat, CompletedAt, checks, _ => false);

    private static DateTimeOffset Day(int n) => CompletedAt.AddDays(n);

    [Fact]
    public void FR394_before_any_check_check_1_is_due_a_day_after_completion()
    {
        Assert.Equal(new FollowUpProgress(1, Day(1), null), Progress());
    }

    [Fact]
    public void FR394_after_a_waiting_check_the_next_is_due_at_completed_at_plus_n_every()
    {
        Assert.Equal(new FollowUpProgress(2, Day(2), null), Progress(new FollowUpCheckRecord(1, FollowUpRules.WaitingOutcome, Day(1).AddMinutes(1))));
        Assert.Equal(
            new FollowUpProgress(3, Day(3), null),
            Progress(new FollowUpCheckRecord(1, FollowUpRules.WaitingOutcome, Day(1)), new FollowUpCheckRecord(2, FollowUpRules.FailedOutcome, Day(2))));
    }

    [Fact]
    public void FR394_a_late_check_stands_for_the_ones_it_missed()
    {
        // Check 1 ran on day 2 (the worker was down): the next is check 3, due on day 3.
        Assert.Equal(new FollowUpProgress(3, Day(3), null), Progress(new FollowUpCheckRecord(1, FollowUpRules.WaitingOutcome, Day(2).AddHours(1))));
    }

    [Fact]
    public void FR394_a_running_check_has_no_next_due_time_or_end_state()
    {
        Assert.Equal(new FollowUpProgress(null, null, null), Progress(new FollowUpCheckRecord(1, null, null)));
    }

    [Theory]
    [InlineData(FollowUpRules.CompletedOutcome)]
    [InlineData(FollowUpRules.ExpiredOutcome)]
    [InlineData(FollowUpRules.StoppedByFailuresOutcome)]
    [InlineData(FollowUpRules.CancelledOutcome)]
    public void FR394_the_latest_checks_final_outcome_is_the_end_state(string outcome)
    {
        Assert.Equal(
            new FollowUpProgress(null, null, outcome),
            Progress(new FollowUpCheckRecord(1, FollowUpRules.WaitingOutcome, Day(1)), new FollowUpCheckRecord(2, outcome, Day(2))));
    }

    [Fact]
    public void FR394_a_pending_check_whose_job_was_cancelled_ends_cancelled()
    {
        var progress = FollowUpRules.Progress(Repeat, CompletedAt, [new FollowUpCheckRecord(1, FollowUpRules.WaitingOutcome, Day(1))], n => n == 2);

        Assert.Equal(new FollowUpProgress(null, null, FollowUpRules.CancelledOutcome), progress);
        Assert.Equal(
            new FollowUpProgress(null, null, FollowUpRules.CancelledOutcome),
            FollowUpRules.Progress(Repeat, CompletedAt, [], n => n == 1));
    }
}
