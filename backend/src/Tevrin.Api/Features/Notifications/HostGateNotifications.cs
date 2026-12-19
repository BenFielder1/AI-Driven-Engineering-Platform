using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-613 (1.1.0): the host's gate notifications for every project kind, behind the engine's
/// <see cref="IGateNotifications"/> hook. A gate raised on an engine or app project's run writes <c>GATE_CREATED</c>,
/// whose outbox job (FR-47) sends <c>gate_required</c> with its one-click links (FR-48); a Build project's gates are
/// announced by the SDLC itself, as before, so nothing is added for them. The 24-hour reminder queues the
/// <c>gate_reminder</c> notification, and the 72-hour mark writes <c>GATE_OVERDUE</c> (its outbox job sends
/// <c>gate_overdue</c>), for every gate. Who is told is the notification job's: a project's Owners, and for an app's
/// workspace the app's owner.
/// </summary>
public sealed class HostGateNotifications(TevrinDbContext db, JobEnqueuer jobs, TimeProvider time) : IGateNotifications
{
    public Task OpenedAsync(PipelineRun run, ApprovalGate gate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(gate);
        if (run.PipelineId == SdlcPack.PipelineId)
        {
            // LifecycleWriter writes the SDLC's GATE_CREATED with the gate (its payload carries the advance's reason).
            return Task.CompletedTask;
        }

        db.AddEvent(
            EventTypes.GateCreated,
            run.ProjectId,
            new { pipelineId = run.PipelineId, pipelineRunId = run.Id, gateId = gate.Id, type = gate.Type, stage = run.CurrentStage },
            SystemActor.Name,
            time.GetUtcNow());
        return Task.CompletedTask;
    }

    public async Task ReminderDueAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gate);
        await jobs.EnqueueAsync(
            EngineJobTypes.Notification,
            new NotificationJobPayload(gate.ProjectId, NotificationType.GateReminder, gate.Id),
            gate.ProjectId,
            cancellationToken,
            now);
    }

    public Task OverdueAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gate);

        // The outbox interceptor queues the gate_overdue notification job with this event.
        db.AddEvent(EventTypes.GateOverdue, gate.ProjectId, new { gateId = gate.Id, type = gate.Type, createdAt = gate.CreatedAt }, SystemActor.Name, now);
        return Task.CompletedTask;
    }
}
