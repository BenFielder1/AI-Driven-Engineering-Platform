using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>
/// FR-394, §4.88 (0.9.0, M78): any error in a repeating check fails that check only. It's recorded <c>failed</c>, the next
/// check is queued, and three in a row stop the series with <c>followup_failed</c>. Only a deferral and the worker's own
/// cancellation reach the job worker. A one-off handler follow-up that waits records <c>followup_expired</c>.
/// </summary>
public class FollowUpCheckFailureTests
{
    private static readonly DateTimeOffset CompletedAt = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private static FollowUpRepeat TenDays => FollowUpRules.Repeat(new FollowUpDefinition("check", []) { Every = "1d", For = "10d" })!;

    /// <summary>Three checks that each throw <paramref name="error"/>: the outcome and next check of each.</summary>
    private static List<FollowUpCheckStep> ThreeChecksThrowing(Exception error)
    {
        var steps = new List<FollowUpCheckStep>();
        var earlier = new List<(int Check, string? Outcome)>();
        for (var check = 1; check <= 3; check++)
        {
            var result = FollowUpCheckFailures.AsFailedCheck(error, CancellationToken.None)!;
            var step = FollowUpRules.AfterCheck(
                TenDays, check, result.Outcome, FollowUpRules.ConsecutiveFailures(earlier), CompletedAt, CompletedAt.AddDays(check));
            steps.Add(step);
            earlier.Add((check, step.Outcome));
        }

        return steps;
    }

    private static void AssertNextQueuedThenStopped(List<FollowUpCheckStep> steps) =>
        Assert.Equal(
            [
                new FollowUpCheckStep("failed", 2, CompletedAt.AddDays(2)),
                new FollowUpCheckStep("failed", 3, CompletedAt.AddDays(3)),
                new FollowUpCheckStep("followup_failed", null, null),
            ],
            steps);

    [Fact]
    public void FR394_a_handler_that_throws_fails_the_check_queues_the_next_and_three_in_a_row_end_with_followup_failed()
    {
        var error = new HttpRequestException("The resolution source is down.");

        var result = FollowUpCheckFailures.AsFailedCheck(error, CancellationToken.None);

        Assert.Equal((StageHandlerOutcome.Failed, "The resolution source is down.", (string?)null), (result!.Outcome, result.Message, result.ErrorCode));
        AssertNextQueuedThenStopped(ThreeChecksThrowing(error));
    }

    [Fact]
    public void FR394_a_transient_job_failure_fails_the_check_instead_of_retrying_it_and_three_in_a_row_end_with_followup_failed()
    {
        var error = new JobFailedException("Rate limited.", transient: true, "PROVIDER_ERROR");

        var result = FollowUpCheckFailures.AsFailedCheck(error, CancellationToken.None);

        Assert.Equal((StageHandlerOutcome.Failed, "Rate limited.", "PROVIDER_ERROR"), (result!.Outcome, result.Message, result.ErrorCode));
        AssertNextQueuedThenStopped(ThreeChecksThrowing(error));
    }

    [Fact]
    public void FR394_a_permanent_job_failure_and_a_timeout_fail_the_check()
    {
        Assert.Equal(StageHandlerOutcome.Failed, FollowUpCheckFailures.AsFailedCheck(new JobFailedException("Bad data.", transient: false), CancellationToken.None)!.Outcome);
        Assert.Equal(StageHandlerOutcome.Failed, FollowUpCheckFailures.AsFailedCheck(new TaskCanceledException("Timed out."), CancellationToken.None)!.Outcome);
    }

    [Fact]
    public void FR394_a_deferral_or_the_workers_cancellation_still_reaches_the_worker()
    {
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();

        Assert.Null(FollowUpCheckFailures.AsFailedCheck(new JobDeferredException("Waiting for the source.", DateTimeOffset.UnixEpoch), CancellationToken.None));
        Assert.Null(FollowUpCheckFailures.AsFailedCheck(new OperationCanceledException(stopping.Token), stopping.Token));
    }

    [Fact]
    public void FR394_a_failure_after_a_waiting_check_starts_a_new_run_of_failures()
    {
        Assert.Equal(1, FollowUpRules.ConsecutiveFailures([(1, "failed"), (2, "waiting"), (3, "failed")]));
        Assert.Equal(
            new FollowUpCheckStep("failed", 5, CompletedAt.AddDays(5)),
            FollowUpRules.AfterCheck(TenDays, 4, StageHandlerOutcome.Failed, 1, CompletedAt, CompletedAt.AddDays(4)));
    }

    [Theory]
    [InlineData(StageHandlerOutcome.Waiting, "followup_expired")]
    [InlineData(StageHandlerOutcome.Completed, "completed")]
    public void FR394_a_one_off_handler_followup_that_waits_records_followup_expired(StageHandlerOutcome result, string outcome) =>
        Assert.Equal(new FollowUpCheckStep(outcome, null, null), FollowUpRules.AfterOneOff(result));

    [Fact]
    public void FR394_a_check_running_when_the_run_is_cancelled_queues_no_next_check()
    {
        var waiting = FollowUpRules.AfterCheck(TenDays, 1, StageHandlerOutcome.Waiting, 0, CompletedAt, CompletedAt.AddDays(1));
        var done = FollowUpRules.AfterCheck(TenDays, 1, StageHandlerOutcome.Completed, 0, CompletedAt, CompletedAt.AddDays(1));

        Assert.Equal(new FollowUpCheckStep("cancelled", null, null), FollowUpRules.WhenCancelled(waiting));
        Assert.Equal(done, FollowUpRules.WhenCancelled(done));
    }
}
