using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Runtime.Notifications;

/// <summary>
/// FR-613 (1.1.0): the host's side of gate notifications, for every gate the engine raises or times. The engine calls it
/// when it raises a gate on a run it drives (<see cref="OpenedAsync"/>, inside the unit of work that adds the gate, so the
/// notification is saved with the gate or not at all), and from <see cref="GateTimerService"/> when a pending gate is 24
/// hours old (<see cref="ReminderDueAsync"/>) or 72 hours old (<see cref="OverdueAsync"/>), inside the transaction that
/// marks the gate. The host decides who is told and how: approval emails with one-time links, the reminder and the
/// overdue notice. The default (<see cref="NoGateNotifications"/>) tells no one.
/// </summary>
public interface IGateNotifications
{
    /// <summary>A gate was raised on <paramref name="run"/>; the gate is added to the context but not saved.</summary>
    Task OpenedAsync(PipelineRun run, ApprovalGate gate, CancellationToken cancellationToken);

    /// <summary>The gate's 24-hour reminder is due; its <c>reminded_at</c> was just set in this transaction.</summary>
    Task ReminderDueAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The gate is 72 hours old and was just marked <c>overdue</c> in this transaction.</summary>
    Task OverdueAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>The default <see cref="IGateNotifications"/>: gates are timed, but no one is told.</summary>
public sealed class NoGateNotifications : IGateNotifications
{
    public Task OpenedAsync(PipelineRun run, ApprovalGate gate, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ReminderDueAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task OverdueAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken) => Task.CompletedTask;
}
