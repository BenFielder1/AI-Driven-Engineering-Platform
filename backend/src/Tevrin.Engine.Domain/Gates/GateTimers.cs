namespace Tevrin.Engine.Domain.Gates;

/// <summary>What the gate-reminder worker should do for a gate right now.</summary>
public sealed record GateTimerActions(bool SendReminder, bool MarkOverdue)
{
    public static GateTimerActions Nothing { get; } = new(false, false);
}

/// <summary>FR-15 / D19: reminders after 24 h, <c>overdue</c> (with a notification) after 72 h. Nothing is decided automatically.</summary>
public static class GateTimers
{
    public static readonly TimeSpan ReminderAfter = TimeSpan.FromHours(24);
    public static readonly TimeSpan OverdueAfter = TimeSpan.FromHours(72);

    /// <summary>
    /// FR-15, FR-611: whether a gate reads as overdue: pending, and flagged by the timer or 72 hours old (so it reads overdue
    /// before the next sweep flags it). A decided gate never does.
    /// </summary>
    public static bool IsOverdue(GateStatus status, DateTimeOffset createdAt, bool flagged, DateTimeOffset now) =>
        status == GateStatus.Pending && (flagged || now - createdAt >= OverdueAfter);

    public static GateTimerActions Evaluate(GateStatus status, DateTimeOffset createdAt, DateTimeOffset now, DateTimeOffset? remindedAt, bool overdue)
    {
        if (status != GateStatus.Pending)
        {
            return GateTimerActions.Nothing;
        }

        var age = now - createdAt;
        var markOverdue = !overdue && age >= OverdueAfter;
        // An overdue gate has had its 72-hour notification; a reminder after it would be a late duplicate.
        var remind = !overdue && !markOverdue && remindedAt is null && age >= ReminderAfter;
        return new GateTimerActions(remind, markOverdue);
    }
}
