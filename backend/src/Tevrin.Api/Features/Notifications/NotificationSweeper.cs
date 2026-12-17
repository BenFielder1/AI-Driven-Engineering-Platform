using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tevrin.Api.Logging;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Triggers;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-15: pending gates get a reminder after 24 hours and are flagged <c>overdue</c> (with a <c>GATE_OVERDUE</c> event and its
/// notification) after 72 hours (<see cref="GateTimers"/>). Nothing is ever decided automatically. Each change is a
/// conditional update in its own transaction with its follow-up (the reminder job, or the event whose outbox job notifies),
/// so concurrent sweeps on several pods act once.
/// </summary>
public sealed partial class GateTimerService(TevrinDbContext db, JobEnqueuer jobs, TimeProvider time, ILogger<GateTimerService> logger)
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
        var candidates = await db.ApprovalGates.Sdlc().AsNoTracking()
            .Where(g => g.Status == GateStatus.Pending && !g.Overdue && g.CreatedAt <= reminderCutoff
                && (g.RemindedAt == null || g.CreatedAt <= overdueCutoff))
            .OrderBy(g => g.CreatedAt)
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
        var updated = await db.ApprovalGates.Sdlc()
            .Where(g => g.Id == gate.Id && g.Status == GateStatus.Pending && !g.Overdue)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Overdue, true), cancellationToken);
        if (updated == 0)
        {
            return false;
        }

        // The outbox interceptor queues the gate_overdue notification job with this event.
        db.AddEvent(EventTypes.GateOverdue, gate.ProjectId, new { gateId = gate.Id, type = gate.Type, createdAt = gate.CreatedAt }, SystemActor.Name, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogOverdue(logger, gate.ProjectId, gate.Id, gate.Type);
        return true;
    }

    private async Task<bool> RemindAsync(ApprovalGate gate, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.ApprovalGates.Sdlc()
            .Where(g => g.Id == gate.Id && g.Status == GateStatus.Pending && !g.Overdue && g.RemindedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RemindedAt, now), cancellationToken);
        if (updated == 0)
        {
            return false;
        }

        await jobs.EnqueueAsync(EngineJobTypes.Notification, new NotificationJobPayload(gate.ProjectId, NotificationType.GateReminder, gate.Id), gate.ProjectId, cancellationToken, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogReminded(logger, gate.ProjectId, gate.Id, gate.Type);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Gate {GateId} ({GateType}) of project {ProjectId} is overdue (72 h).")]
    private static partial void LogOverdue(ILogger logger, Guid projectId, Guid gateId, LoggedKey gateType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Gate {GateId} ({GateType}) of project {ProjectId}: 24-hour reminder queued.")]
    private static partial void LogReminded(ILogger logger, Guid projectId, Guid gateId, LoggedKey gateType);
}

/// <summary>
/// The notification background loop: every <see cref="NotificationOptions.DeliverySweepInterval"/> it retries due channel
/// deliveries (FR-49), every <see cref="NotificationOptions.GateSweepInterval"/> it runs the gate timers (FR-15), and every
/// <see cref="NotificationOptions.DatabaseExpirySweepInterval"/> it queues the database expiry sweep job (FR-155), and every
/// <see cref="NotificationOptions.ConnectionExpirySweepInterval"/> it warns of Jira and Linear tokens about to expire (FR-165), and every
/// <see cref="NotificationOptions.DigestSweepInterval"/> it sends the daily email digests that are due (FR-591).
/// Every pass it also queues due pipeline schedule fires (FR-336) and retries due app webhook deliveries (FR-498), hourly it
/// deletes expired webhook deliveries (FR-337, and FR-498's after 30 days),
/// and daily app idempotency keys past their 24 hours (FR-492).
/// Tests turn the loop off (<c>Notifications:SweepEnabled=false</c>) and call the steps directly.
/// </summary>
public sealed partial class NotificationSweeper(
    IServiceScopeFactory scopes,
    IOptions<NotificationOptions> options,
    TimeProvider time,
    ILogger<NotificationSweeper> logger) : BackgroundService
{
    /// <summary>How often expired webhook deliveries are deleted (FR-337).</summary>
    public static readonly TimeSpan WebhookDeliveryPruneInterval = TimeSpan.FromHours(1);

    private readonly NotificationOptions _options = options.Value;

    /// <summary>One retry pass over due deliveries; returns how many were attempted.</summary>
    public async Task<int> RetryDueDeliveriesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDispatcher>()
            .DeliverDueAsync(null, _options.SweepBatchSize, cancellationToken);
    }

    /// <summary>FR-498, §4.114, D-1.0.0-64: queues due app webhook retries as jobs (never sends here, so a slow receiver
    /// can't hold up the other sweeps); returns how many were queued.</summary>
    public async Task<int> QueueDueAppWebhookDeliveriesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<Tevrin.Platform.Apps.AppWebhookDispatcher>()
            .QueueDueAsync(_options.SweepBatchSize, cancellationToken);
    }

    /// <summary>FR-498, §4.114: deletes app webhook deliveries past their 30 days; returns how many.</summary>
    public async Task<int> PruneAppWebhookDeliveriesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<Tevrin.Platform.Apps.AppWebhookDispatcher>().PruneAsync(cancellationToken);
    }

    /// <summary>One gate-timer pass; returns how many gates changed.</summary>
    public async Task<int> RunGateTimersAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GateTimerService>().RunAsync(cancellationToken);
    }

    /// <summary>FR-336, §4.71: claims due pipeline schedules and queues their <c>trigger.fire</c> jobs; returns how many.</summary>
    public async Task<int> QueueDueScheduleFiresAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PipelineSchedules>().QueueDueFiresAsync(cancellationToken);
    }

    /// <summary>FR-337, §5: deletes webhook deliveries past their 30-day retention; returns how many.</summary>
    public async Task<int> PruneWebhookDeliveriesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PipelineWebhooks>().PruneDeliveriesAsync(cancellationToken);
    }

    /// <summary>How often expired idempotency keys are deleted (FR-492, §4.113: daily).</summary>
    public static readonly TimeSpan IdempotencyKeyPruneInterval = TimeSpan.FromDays(1);

    /// <summary>FR-492, §4.113: deletes app idempotency keys older than 24 hours; returns how many.</summary>
    public async Task<int> PruneIdempotencyKeysAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<Tevrin.Platform.Runs.AppRunMaintenance>().PruneIdempotencyKeysAsync(cancellationToken);
    }

    /// <summary>FR-165: one tracker connection expiry pass; returns how many connections' owners were warned.</summary>
    public async Task<int> RunConnectionExpirySweepAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<Trackers.TrackerConnectionExpirySweepService>().RunAsync(cancellationToken);
    }

    /// <summary>FR-591, §4.142: sends the daily email digests that are due; returns how many.</summary>
    public async Task<int> RunDigestSweepAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDigestService>().RunAsync(cancellationToken);
    }

    /// <summary>
    /// FR-155: queues the <c>database_expiry_sweep</c> job unless one is already waiting or running. Provider calls happen in
    /// the job, on the worker's queue, so a slow platform never holds up this loop. Returns whether one was queued.
    /// </summary>
    public async Task<bool> QueueDatabaseExpirySweepAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        if (await db.Jobs.AsNoTracking().AnyAsync(j => j.Type == SdlcJobTypes.DatabaseExpirySweep && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running), cancellationToken))
        {
            return false;
        }

        scope.ServiceProvider.GetRequiredService<JobEnqueuer>().Enqueue(SdlcJobTypes.DatabaseExpirySweep, new { }, null, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.SweepEnabled)
        {
            LogDisabled(logger);
            return;
        }

        DateTimeOffset? lastGateSweep = null;
        DateTimeOffset? lastDatabaseSweep = null;
        DateTimeOffset? lastConnectionSweep = null;
        DateTimeOffset? lastDigestSweep = null;
        DateTimeOffset? lastDeliveryPrune = null;
        DateTimeOffset? lastKeyPrune = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RetryDueDeliveriesAsync(stoppingToken);
                await QueueDueAppWebhookDeliveriesAsync(stoppingToken);
                await QueueDueScheduleFiresAsync(stoppingToken);
                var now = time.GetUtcNow();
                if (lastDeliveryPrune is null || now - lastDeliveryPrune >= WebhookDeliveryPruneInterval)
                {
                    await PruneWebhookDeliveriesAsync(stoppingToken);
                    await PruneAppWebhookDeliveriesAsync(stoppingToken);
                    lastDeliveryPrune = now;
                }

                if (lastKeyPrune is null || now - lastKeyPrune >= IdempotencyKeyPruneInterval)
                {
                    await PruneIdempotencyKeysAsync(stoppingToken);
                    lastKeyPrune = now;
                }

                if (lastGateSweep is null || now - lastGateSweep >= _options.GateSweepInterval)
                {
                    await RunGateTimersAsync(stoppingToken);
                    lastGateSweep = now;
                }

                if (lastDatabaseSweep is null || now - lastDatabaseSweep >= _options.DatabaseExpirySweepInterval)
                {
                    await QueueDatabaseExpirySweepAsync(stoppingToken);
                    lastDatabaseSweep = now;
                }

                if (lastConnectionSweep is null || now - lastConnectionSweep >= _options.ConnectionExpirySweepInterval)
                {
                    await RunConnectionExpirySweepAsync(stoppingToken);
                    lastConnectionSweep = now;
                }

                if (lastDigestSweep is null || now - lastDigestSweep >= _options.DigestSweepInterval)
                {
                    await RunDigestSweepAsync(stoppingToken);
                    lastDigestSweep = now;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is DbException or DbUpdateException or InvalidOperationException or TimeoutException)
            {
                // The database may be unavailable or not migrated yet; try again on the next pass.
                LogSweepFailed(logger, ex);
            }

            try
            {
                await Task.Delay(_options.DeliverySweepInterval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Notification sweep is disabled (Notifications:SweepEnabled=false).")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification sweep failed; retrying on the next pass.")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
