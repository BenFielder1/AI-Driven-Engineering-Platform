using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Apps;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Apps;

/// <summary>FR-498: the job that makes attempt <see cref="Attempt"/> + 1 of an app webhook delivery (0: its first; the
/// sweeper queues the retries).</summary>
public sealed record AppWebhookDeliveryJob(Guid DeliveryId, int Attempt = 0);

/// <summary>
/// FR-498, §4.114 (1.0.0, M104) outbox: whoever changes a run or gate in an app's workspace (the API's job worker, an
/// owner's decision, the consumer API), the same <c>SaveChanges</c> — the same transaction — records one delivery per
/// subscribed, unpaused webhook of the app and queues its <see cref="PlatformJobTypes.AppWebhookDelivery"/> job, which
/// <c>api</c> runs. Nothing is recorded for a save that fails or rolls back, and a retried save doesn't record a second.
/// Only saves that add a run or gate, or change a run's or gate's status, read anything: the app of the projects involved
/// (one indexed query), then that app's webhooks. Synchronous saves record nothing (none changes runs or gates).
/// A delivery's <c>run.status</c> is the run's derived status (§4.57, <see cref="RunViewRules.DeriveStatus"/>) as this save
/// leaves it, so a <c>gate.pending</c> delivery reads <c>waiting_on_gate</c>.
/// </summary>
public sealed class AppWebhookOutboxInterceptor(TimeProvider time) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is TevrinDbContext db)
        {
            await RecordAsync(db, cancellationToken);
        }

        return result;
    }

    private sealed record Occurred(Guid ProjectId, Guid RunId, Guid? GateId, string Type);

    private async Task RecordAsync(TevrinDbContext db, CancellationToken cancellationToken)
    {
        var occurred = Changes(db);
        if (occurred.Count == 0)
        {
            return;
        }

        var projectIds = occurred.Select(o => o.ProjectId).Distinct().ToList();
        var apps = db.ChangeTracker.Entries<AppWorkspace>()
            .Where(e => e.State == EntityState.Added && projectIds.Contains(e.Entity.ProjectId))
            .ToDictionary(e => e.Entity.ProjectId, e => e.Entity.AppId);
        foreach (var w in await db.AppWorkspaces.AsNoTracking()
            .Where(w => projectIds.Contains(w.ProjectId))
            .Select(w => new { w.ProjectId, w.AppId })
            .ToListAsync(cancellationToken))
        {
            apps[w.ProjectId] = w.AppId;
        }

        if (apps.Count == 0)
        {
            return;
        }

        var appIds = apps.Values.Distinct().ToList();
        var hooks = await db.AppWebhooks.AsNoTracking()
            .Where(h => appIds.Contains(h.AppId) && !h.Paused)
            .Select(h => new { h.Id, h.AppId, h.Events })
            .ToListAsync(cancellationToken);
        if (hooks.Count == 0)
        {
            return;
        }

        // Each event's run status as this save leaves it, and a gate event's stage; the run is usually in this save, else read.
        var runs = await RunStatesAsync(db, [.. occurred.Select(o => o.RunId).Distinct()], cancellationToken);
        var recorded = db.ChangeTracker.Entries<AppWebhookDelivery>()
            .Where(e => e.State == EntityState.Added)
            .Select(e => (e.Entity.WebhookId, e.Entity.EventType, e.Entity.RunId, e.Entity.GateId))
            .ToHashSet();
        var now = time.GetUtcNow();
        foreach (var o in occurred)
        {
            if (!apps.TryGetValue(o.ProjectId, out var appId))
            {
                continue;
            }

            var state = runs.GetValueOrDefault(o.RunId);
            foreach (var hook in hooks.Where(h => h.AppId == appId && AppWebhookEvents.Receives(h.Events, o.Type)))
            {
                if (!recorded.Add((hook.Id, o.Type, o.RunId, o.GateId)))
                {
                    continue;
                }

                var delivery = db.AppWebhookDeliveries.Add(new AppWebhookDelivery
                {
                    WebhookId = hook.Id,
                    EventType = o.Type,
                    RunId = o.RunId,
                    GateId = o.GateId,
                    RunStatus = state?.Status,
                    Stage = o.GateId is null ? null : state?.Stage,
                    Status = AppWebhookDeliveryStatus.Pending,
                    NextAttemptAt = now + AppWebhookRules.QueueLease, // queued below; the sweeper re-queues it only if the job is lost
                    CreatedAt = now,
                }).Entity;
                db.Jobs.Add(AppWebhookDispatcher.Job(delivery.Id, 0, now));
            }
        }
    }

    /// <summary>The run and gate changes of this save that are §4.114 events (tracked entities; a status set with
    /// <c>ExecuteUpdate</c> is never an event: only cancelled gates are written that way).</summary>
    private static List<Occurred> Changes(TevrinDbContext db)
    {
        var occurred = new List<Occurred>();
        foreach (var entry in db.ChangeTracker.Entries<PipelineRun>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            var added = entry.State == EntityState.Added;
            var status = entry.Property(r => r.Status);
            if (!added && !status.IsModified)
            {
                continue;
            }

            var run = entry.Entity;
            if (AppWebhookEvents.ForRun(added, added ? null : status.OriginalValue, run.Status, run.Outcome) is { } type)
            {
                occurred.Add(new Occurred(run.ProjectId, run.Id, null, type));
            }
        }

        foreach (var entry in db.ChangeTracker.Entries<ApprovalGate>())
        {
            if (entry.Entity.PipelineRunId is not { } runId || entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            var added = entry.State == EntityState.Added;
            var status = entry.Property(g => g.Status);
            if ((added || status.IsModified)
                && AppWebhookEvents.ForGate(added, added ? null : status.OriginalValue, entry.Entity.Status) is { } type)
            {
                occurred.Add(new Occurred(entry.Entity.ProjectId, runId, entry.Entity.Id, type));
            }
        }

        return occurred;
    }

    private sealed record RunState(string Status, string Stage);

    private sealed record StoredRun(Guid ProjectId, GenericRunStatus Status, string Stage);

    /// <summary>
    /// §4.57: each run's derived status and stage as this save leaves them: its status (tracked, else stored), whether it
    /// has a pending gate and a queued or running <c>stage.run</c> job, from this save's tracked gates and jobs and the
    /// stored ones it doesn't touch (one query each).
    /// </summary>
    private static async Task<Dictionary<Guid, RunState>> RunStatesAsync(TevrinDbContext db, List<Guid> runIds, CancellationToken cancellationToken)
    {
        var stored = new Dictionary<Guid, StoredRun>();
        foreach (var entry in db.ChangeTracker.Entries<PipelineRun>().Where(e => runIds.Contains(e.Entity.Id)))
        {
            stored[entry.Entity.Id] = new StoredRun(entry.Entity.ProjectId, entry.Entity.Status, entry.Entity.CurrentStage);
        }

        var missing = runIds.Where(id => !stored.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            foreach (var r in await db.PipelineRuns.AsNoTracking()
                .Where(r => missing.Contains(r.Id))
                .Select(r => new { r.Id, r.ProjectId, r.Status, r.CurrentStage })
                .ToListAsync(cancellationToken))
            {
                stored[r.Id] = new StoredRun(r.ProjectId, r.Status, r.CurrentStage);
            }
        }

        var pendingGates = await PendingGateRunsAsync(db, runIds, cancellationToken);
        var activeJobs = await ActiveJobRunsAsync(db, [.. stored.Values.Select(r => (Guid?)r.ProjectId).Distinct()], cancellationToken);
        return stored.ToDictionary(
            r => r.Key,
            r => new RunState(RunViewRules.DeriveStatus(r.Value.Status, pendingGates.Contains(r.Key), activeJobs.Contains(r.Key)).ToWire(), r.Value.Stage));
    }

    private static async Task<HashSet<Guid>> PendingGateRunsAsync(TevrinDbContext db, List<Guid> runIds, CancellationToken cancellationToken)
    {
        var tracked = db.ChangeTracker.Entries<ApprovalGate>()
            .Where(e => e.Entity.PipelineRunId is { } runId && runIds.Contains(runId))
            .ToList();
        var pending = tracked
            .Where(e => e.State != EntityState.Deleted && e.Entity.Status == GateStatus.Pending)
            .Select(e => e.Entity.PipelineRunId!.Value)
            .ToHashSet();
        var trackedIds = tracked.Select(e => e.Entity.Id).ToList();
        List<Guid?> runs = [.. runIds.Select(id => (Guid?)id)];
        foreach (var runId in await db.ApprovalGates.AsNoTracking()
            .Where(g => runs.Contains(g.PipelineRunId) && g.Status == GateStatus.Pending && !trackedIds.Contains(g.Id))
            .Select(g => g.PipelineRunId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken))
        {
            pending.Add(runId);
        }

        return pending;
    }

    private static async Task<HashSet<Guid>> ActiveJobRunsAsync(TevrinDbContext db, List<Guid?> projectIds, CancellationToken cancellationToken)
    {
        var tracked = db.ChangeTracker.Entries<Job>().Where(e => e.Entity.Type == EngineJobTypes.StageRun).ToList();
        var payloads = tracked
            .Where(e => e.State != EntityState.Deleted && IsActive(e.Entity.Status))
            .Select(e => e.Entity.Payload)
            .ToList();
        var trackedIds = tracked.Select(e => e.Entity.Id).ToList();
        payloads.AddRange(await db.Jobs.AsNoTracking()
            .Where(j => projectIds.Contains(j.ProjectId) && j.Type == EngineJobTypes.StageRun
                && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running) && !trackedIds.Contains(j.Id))
            .Select(j => j.Payload)
            .ToListAsync(cancellationToken));
        return [.. payloads.Select(StageRunPayload.Parse).OfType<StageRunPayload>().Select(p => p.RunId)];
    }

    private static bool IsActive(JobStatus status) => status is JobStatus.Queued or JobStatus.Running;
}
