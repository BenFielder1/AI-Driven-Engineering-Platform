using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Platform.Domain.Apps;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Apps;

/// <summary>FR-498: the job that sends one app webhook delivery (its first attempt; the sweep sends the retries).</summary>
public sealed record AppWebhookDeliveryJob(Guid DeliveryId);

/// <summary>
/// FR-498, §4.114 (1.0.0, M104) outbox: whoever changes a run or gate in an app's workspace (the API's job worker, an
/// owner's decision, the consumer API), the same <c>SaveChanges</c> — the same transaction — records one delivery per
/// subscribed, unpaused webhook of the app and queues its <see cref="PlatformJobTypes.AppWebhookDelivery"/> job, which
/// <c>api</c> runs. Nothing is recorded for a save that fails or rolls back, and a retried save doesn't record a second.
/// Only saves that add a run or gate, or change a run's or gate's status, read anything: the app of the projects involved
/// (one indexed query), then that app's webhooks. Synchronous saves record nothing (none changes runs or gates).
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

    private sealed record Occurred(Guid ProjectId, Guid RunId, Guid? GateId, string Type, string? RunStatus);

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

        // A gate event names the stage the run was at; a gate's run is usually in this save too, else it is read.
        var runs = await RunStatesAsync(db, [.. occurred.Where(o => o.GateId is not null).Select(o => o.RunId)], cancellationToken);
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
                    RunStatus = o.RunStatus ?? state?.Status,
                    Stage = o.GateId is null ? null : state?.Stage,
                    Status = AppWebhookDeliveryStatus.Pending,
                    NextAttemptAt = now,
                    CreatedAt = now,
                }).Entity;
                db.Jobs.Add(new Job
                {
                    Type = PlatformJobTypes.AppWebhookDelivery,
                    Payload = TevrinJson.Serialize(new AppWebhookDeliveryJob(delivery.Id)),
                    Status = JobStatus.Queued,
                    RunAfter = now,
                    CreatedAt = now,
                });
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
                occurred.Add(new Occurred(run.ProjectId, run.Id, null, type, run.Status.ToWire()));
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
                occurred.Add(new Occurred(entry.Entity.ProjectId, runId, entry.Entity.Id, type, null));
            }
        }

        return occurred;
    }

    private sealed record RunState(string Status, string Stage);

    private static async Task<Dictionary<Guid, RunState>> RunStatesAsync(TevrinDbContext db, List<Guid> runIds, CancellationToken cancellationToken)
    {
        var states = new Dictionary<Guid, RunState>();
        if (runIds.Count == 0)
        {
            return states;
        }

        foreach (var entry in db.ChangeTracker.Entries<PipelineRun>().Where(e => runIds.Contains(e.Entity.Id)))
        {
            states[entry.Entity.Id] = new RunState(entry.Entity.Status.ToWire(), entry.Entity.CurrentStage);
        }

        var missing = runIds.Where(id => !states.ContainsKey(id)).Distinct().ToList();
        if (missing.Count > 0)
        {
            foreach (var r in await db.PipelineRuns.AsNoTracking()
                .Where(r => missing.Contains(r.Id))
                .Select(r => new { r.Id, r.Status, r.CurrentStage })
                .ToListAsync(cancellationToken))
            {
                states[r.Id] = new RunState(r.Status.ToWire(), r.CurrentStage);
            }
        }

        return states;
    }
}
