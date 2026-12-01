using System.Globalization;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-394, §4.88 (0.9.0): repeating follow-ups. A <c>followups:</c> entry <c>{ stage, every, for }</c> runs its handler
/// stage as checks: check <c>n</c> is due at <c>completed_at + n × every</c> (never counted from when the previous one ran,
/// so delays don't drift), and the last check is the largest <c>n</c> with <c>n × every ≤ for</c>. Each check is labelled
/// <c>followup:&lt;every&gt;#&lt;n&gt;</c> and its result decides the next (<see cref="AfterCheck"/>). Pure.
/// </summary>
public static partial class FollowUpRules
{
    /// <summary>FR-394: the shortest <c>every</c>.</summary>
    public static readonly TimeSpan MinEvery = TimeSpan.FromHours(1);

    /// <summary>FR-394: the longest <c>for</c>.</summary>
    public static readonly TimeSpan MaxFor = TimeSpan.FromDays(400);

    /// <summary>FR-394: consecutive failed checks that stop a repeating follow-up.</summary>
    public const int MaxConsecutiveFailures = 3;

    /// <summary>FR-394: the outcome of a check whose handler is still waiting and whose next check is queued.</summary>
    public const string WaitingOutcome = "waiting";

    /// <summary>FR-394: the outcome of a failed check whose next check is still due.</summary>
    public const string FailedOutcome = "failed";

    /// <summary>FR-394: the outcome of a check that completed the follow-up.</summary>
    public const string CompletedOutcome = "completed";

    /// <summary>FR-394: the outcome of the last check when the next would fall after <c>completed_at + for</c>.</summary>
    public const string ExpiredOutcome = "followup_expired";

    /// <summary>FR-394: the outcome of the check that made <see cref="MaxConsecutiveFailures"/> failures in a row.</summary>
    public const string StoppedByFailuresOutcome = "followup_failed";

    /// <summary>FR-394: the outcome of a check whose follow-ups were cancelled while it ran (nothing more is queued).</summary>
    public const string CancelledOutcome = "cancelled";

    /// <summary>
    /// FR-394: what a one-off (<c>after</c>) handler follow-up records: <c>completed</c>, or, for <c>Waiting</c>, which has
    /// no later check, <see cref="ExpiredOutcome"/>. (A failure fails its job like any one-off follow-up.)
    /// </summary>
    public static FollowUpCheckStep AfterOneOff(StageHandlerOutcome result) =>
        new(result == StageHandlerOutcome.Completed ? CompletedOutcome : ExpiredOutcome, null, null);

    /// <summary>
    /// FR-394, §4.88: <paramref name="step"/> when the completed run's follow-ups were cancelled while the check ran: a
    /// step that would queue a next check queues none and records <see cref="CancelledOutcome"/>; a final one is unchanged.
    /// </summary>
    public static FollowUpCheckStep WhenCancelled(FollowUpCheckStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.NextCheck is null ? step : new FollowUpCheckStep(CancelledOutcome, null, null);
    }

    /// <summary>FR-394: the label of check <paramref name="check"/> (from 1) of a repeat every <paramref name="every"/>:
    /// <c>followup:&lt;every&gt;#&lt;n&gt;</c>.</summary>
    public static string CheckLabel(string every, int check)
    {
        ArgumentNullException.ThrowIfNull(every);
        ArgumentOutOfRangeException.ThrowIfLessThan(check, 1);
        return $"{LabelPrefix}{every}#{check.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>FR-394: the interval and check number of a check label, or <c>null</c> when it isn't one.</summary>
    public static (string Every, int Check)? ReadCheckLabel(string? label)
    {
        if (!IsLabel(label))
        {
            return null;
        }

        var body = label![LabelPrefix.Length..];
        var hash = body.IndexOf('#', StringComparison.Ordinal);
        if (hash <= 0 || hash == body.Length - 1)
        {
            return null;
        }

        var digits = body[(hash + 1)..];
        return digits.All(char.IsAsciiDigit)
            && digits[0] != '0'
            && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var check)
            && ParseDuration(body[..hash]) is not null
                ? (body[..hash], check)
                : null;
    }

    /// <summary>FR-394: the parsed repeat of <paramref name="followUp"/> (its interval, length and last check), or
    /// <c>null</c> when it doesn't repeat or its durations don't parse (the validator rejects those).</summary>
    public static FollowUpRepeat? Repeat(FollowUpDefinition followUp)
    {
        ArgumentNullException.ThrowIfNull(followUp);
        if (ParseDuration(followUp.Every) is not { } every || ParseDuration(followUp.For) is not { } length || length < every)
        {
            return null;
        }

        return new FollowUpRepeat(every, length, LastCheck(every, length));
    }

    /// <summary>§4.88: the last check: the largest <c>n</c> with <c>n × every ≤ for</c>.</summary>
    public static int LastCheck(TimeSpan every, TimeSpan length)
    {
        if (every <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(every), every, "The interval must be positive.");
        }

        return (int)Math.Min(int.MaxValue, length.Ticks / every.Ticks);
    }

    /// <summary>§4.88: check <paramref name="check"/>'s due time, <c>completed_at + n × every</c>.</summary>
    public static DateTimeOffset CheckDueAt(DateTimeOffset completedAt, TimeSpan every, int check) =>
        completedAt + TimeSpan.FromTicks(every.Ticks * check);

    /// <summary>
    /// FR-394: the failed checks in a row just before a check, from the outcomes of the earlier checks of the same repeat
    /// (any order): counted down from the latest while each is <see cref="FailedOutcome"/>.
    /// </summary>
    public static int ConsecutiveFailures(IEnumerable<(int Check, string? Outcome)> earlier)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        var count = 0;
        foreach (var (_, outcome) in earlier.OrderByDescending(e => e.Check))
        {
            if (!string.Equals(outcome, FailedOutcome, StringComparison.Ordinal))
            {
                break;
            }

            count++;
        }

        return count;
    }

    /// <summary>
    /// §4.88: what check <paramref name="check"/> of <paramref name="repeat"/> leads to, given its handler's
    /// <paramref name="result"/>, the failed checks in a row before it, and the time it finished. <c>Completed</c> stops.
    /// A third failure in a row stops with <see cref="StoppedByFailuresOutcome"/>. Otherwise (<c>Waiting</c>, or a failure)
    /// the next check is queued: the first one due after <paramref name="now"/> (a check that ran late stands for the ones
    /// it missed, so each missed check runs once and later due times don't change). When that would fall after
    /// <c>completed_at + for</c>, this check is the last, and records <see cref="ExpiredOutcome"/>.
    /// </summary>
    public static FollowUpCheckStep AfterCheck(
        FollowUpRepeat repeat, int check, StageHandlerOutcome result, int failuresBefore, DateTimeOffset completedAt, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        ArgumentOutOfRangeException.ThrowIfLessThan(check, 1);
        if (result == StageHandlerOutcome.Completed)
        {
            return new FollowUpCheckStep(CompletedOutcome, null, null);
        }

        if (result == StageHandlerOutcome.Failed && failuresBefore + 1 >= MaxConsecutiveFailures)
        {
            return new FollowUpCheckStep(StoppedByFailuresOutcome, null, null);
        }

        var next = check + 1;
        while (next <= repeat.LastCheck && CheckDueAt(completedAt, repeat.Every, next) <= now)
        {
            next++;
        }

        if (next > repeat.LastCheck)
        {
            return new FollowUpCheckStep(ExpiredOutcome, null, null);
        }

        return new FollowUpCheckStep(
            result == StageHandlerOutcome.Failed ? FailedOutcome : WaitingOutcome, next, CheckDueAt(completedAt, repeat.Every, next));
    }

    /// <summary>
    /// FR-394, §4.88 (read model): the progress of <paramref name="repeat"/> on a run completed at
    /// <paramref name="completedAt"/>, from its stored <paramref name="checks"/>. With none, check 1 is pending. After a
    /// <c>waiting</c> or <c>failed</c> check, the next is the first one due after that check ended (as
    /// <see cref="AfterCheck"/> queued it). A pending check whose job was cancelled (<paramref name="cancelled"/>, by its
    /// number) ends the follow-up <see cref="CancelledOutcome"/>. Any other outcome of the latest check is the end state.
    /// </summary>
    public static FollowUpProgress Progress(
        FollowUpRepeat repeat, DateTimeOffset completedAt, IReadOnlyCollection<FollowUpCheckRecord> checks, Func<int, bool> cancelled)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(cancelled);
        var latest = checks.MaxBy(c => c.Check);
        int next;
        if (latest is null)
        {
            next = 1;
        }
        else if (latest.ExitedAt is not { } exitedAt)
        {
            return new FollowUpProgress(null, null, null);
        }
        else if (latest.Outcome is WaitingOutcome or FailedOutcome)
        {
            next = latest.Check + 1;
            while (next <= repeat.LastCheck && CheckDueAt(completedAt, repeat.Every, next) <= exitedAt)
            {
                next++;
            }

            if (next > repeat.LastCheck)
            {
                return new FollowUpProgress(null, null, ExpiredOutcome);
            }
        }
        else
        {
            return new FollowUpProgress(null, null, latest.Outcome);
        }

        return cancelled(next)
            ? new FollowUpProgress(null, null, CancelledOutcome)
            : new FollowUpProgress(next, CheckDueAt(completedAt, repeat.Every, next), null);
    }
}

/// <summary>FR-394: one check of a repeating follow-up as stored: its number, outcome and exit time (<c>null</c> while it runs).</summary>
public sealed record FollowUpCheckRecord(int Check, string? Outcome, DateTimeOffset? ExitedAt);

/// <summary>
/// FR-394 (0.9.0, read model): where a repeating follow-up stands: the next check and when it is due while one is pending,
/// or its end state (<c>completed</c>, <c>followup_expired</c>, <c>followup_failed</c> or <c>cancelled</c>) once it has
/// stopped. All three are <c>null</c> while a check runs.
/// </summary>
public sealed record FollowUpProgress(int? NextCheck, DateTimeOffset? NextDueAt, string? EndState);

/// <summary>FR-394: a parsed repeat: its interval <see cref="Every"/>, its length <see cref="For"/> and its last check.</summary>
public sealed record FollowUpRepeat(TimeSpan Every, TimeSpan For, int LastCheck);

/// <summary>
/// FR-394: what a check leads to: the <see cref="Outcome"/> its stage execution records and, when the follow-up goes on,
/// the next check and its due time.
/// </summary>
public sealed record FollowUpCheckStep(string Outcome, int? NextCheck, DateTimeOffset? NextDueAt);

/// <summary>
/// FR-394: the fact a follow-up handler gets: its label (<c>followup:&lt;duration&gt;</c>, or a repeat's
/// <c>followup:&lt;every&gt;#&lt;n&gt;</c>), the check number (1 for a one-off follow-up) and the run's completion time.
/// </summary>
public sealed record FollowUpFact(string Label, int Check, DateTimeOffset CompletedAt);
