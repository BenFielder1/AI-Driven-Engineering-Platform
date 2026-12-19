using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Runtime.Notifications;

/// <summary>
/// FR-15, FR-613 (1.1.0): every pending gate, of a Build project's run or an engine project's, gets a reminder after 24
/// hours and is flagged <c>overdue</c> after 72 hours (<see cref="GateTimers"/>). Nothing is ever decided automatically.
/// Each change is a conditional update in its own transaction with its follow-up from the host
/// (<see cref="IGateNotifications"/>: the reminder, or the overdue notice), so concurrent sweeps on several pods act once.
/// </summary>
public sealed partial class GateTimerService(
    IEngineDbContext db,
    IGateNotifications notifications,
    TimeProvider time,
    ILogger<GateTimerService> logger)
{
    private const int BatchSize = 200;

    /// <summary>Applies due reminders and overdue flags; returns how many gates changed.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var reminderCutoff = now - GateTimers.ReminderAfter;
        var overdueCutoff = now - GateTimers.OverdueAfter;
        // Only gates with something due: not yet reminded, or old enough to be overdue. A reminded gate waiting for its
        // 72-hour mark would otherwise fill the batch and starve newer gates of their reminders.
        var candidates = await db.ApprovalGates.AsNoTracking()
            .Where(g => g.Status == GateStatus.Pending && !g.Overdue && g.CreatedAt <= reminderCutoff
                && (g.RemindedAt == null || g.CreatedAt <= overdueCutoff))
            .OrderBy(g => g.CreatedAt)
            .ThenBy(g => g.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var gate in candidates)
        {
            var actions = GateTimers.Evaluate(gate.Status, gate.CreatedAt, now, gate.RemindedAt, gate.Overdue);
            if (actions.MarkOverdue && await MarkOverdueAsync(gate, now, cancellationToken))
            {
                changed++;
            }
            else if (actions.SendReminder && await RemindAsync(gate, now, cancellationToken))
            {
                changed++;
            }
        }

        return changed;
    }

    private async Task<bool> MarkOverdueAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.ApprovalGates
            .Where(g => g.Id == gate.Id && g.Status == GateStatus.Pending && !g.Overdue)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Overdue, true), cancellationToken);
        if (updated == 0)
        {
            return false;
        }

        gate.Overdue = true;
        await notifications.OverdueAsync(gate, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogOverdue(logger, gate.ProjectId, gate.Id, gate.Type);
        return true;
    }

    private async Task<bool> RemindAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.ApprovalGates
            .Where(g => g.Id == gate.Id && g.Status == GateStatus.Pending && !g.Overdue && g.RemindedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RemindedAt, now), cancellationToken);
        if (updated == 0)
        {
            return false;
        }

        gate.RemindedAt = now;
        await notifications.ReminderDueAsync(gate, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogReminded(logger, gate.ProjectId, gate.Id, gate.Type);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Gate {GateId} ({GateType}) of project {ProjectId} is overdue (72 h).")]
    private static partial void LogOverdue(ILogger logger, Guid projectId, Guid gateId, LoggedKey gateType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Gate {GateId} ({GateType}) of project {ProjectId}: 24-hour reminder queued.")]
    private static partial void LogReminded(ILogger logger, Guid projectId, Guid gateId, LoggedKey gateType);

    /// <summary>
    /// FR-269–FR-271: the gate key as 1.0.0 logged it (the host's <c>LoggedKey</c>: <see cref="KeyNames.ToPascalCase"/>, e.g.
    /// <c>PreRelease</c>), built only when a line is written, so the log messages and their state are unchanged; an engine
    /// gate's key renders the same way.
    /// </summary>
    private readonly record struct LoggedKey(string Key)
    {
        public static implicit operator LoggedKey(string key) => new(key);

        public override string ToString() => KeyNames.ToPascalCase(Key);
    }
}
