using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-394, §4.88 (0.9.0): a repeating follow-up check fails that check only. Any exception its handler (or the storing of
/// its output) throws, permanent or transient, is the check's failure: the check is recorded <c>failed</c>, counts toward
/// the three-in-a-row stop, and the next check stays due. The job worker's retries aren't used within a check, because a
/// retry that ran out would dead-letter the job and end the series. Only a deferral and the job's own cancellation (the
/// worker stopping) still reach the worker.
/// </summary>
public static class FollowUpCheckFailures
{
    /// <summary>
    /// The failed result <paramref name="exception"/> stands for in a repeating check, or <c>null</c> when it must reach the
    /// worker (a <see cref="JobDeferredException"/>, or cancellation of <paramref name="cancellationToken"/>). The result
    /// keeps a <see cref="JobFailedException"/>'s error code; any other exception has none.
    /// </summary>
    public static StageHandlerResult? AsFailedCheck(Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is JobDeferredException || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            return null;
        }

        return new StageHandlerResult(StageHandlerOutcome.Failed, exception.Message)
        {
            ErrorCode = exception is JobFailedException failed ? failed.ErrorCode : null,
        };
    }
}
