using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Infrastructure.Persistence;

/// <summary>FR-444: what belongs to one official pack: its pipelines and the keys of their project-scope artifacts.</summary>
public sealed record OfficialPackScope(string PackId, IReadOnlyCollection<string> PipelineIds, IReadOnlyCollection<string> ProjectArtifactKeys);

/// <summary>
/// FR-444, §4.102 (1.0.0): moves each SDLC project's runs of an official pack into a new engine project. For each SDLC
/// project P and official pack K for which P has a run, schedule, webhook, project-scope artifact or feedback entry of K's
/// pipelines, in one transaction per (P, K): an engine project <c>"&lt;P&gt; · &lt;K's title&gt;"</c> bound to K, with P's
/// members and roles, LLM and notification settings; then, re-pointed by <c>project_id</c> with ids unchanged, K's
/// <c>pipeline_runs</c>, their <c>artifacts</c>, <c>approval_gates</c>, <c>agent_runs</c>, <c>state_transitions</c> and
/// queued or past <c>jobs</c> (<c>stage.run</c> by run, <c>trigger.fire</c> by schedule, <c>gate.timer</c> by gate); K's
/// <c>pipeline_schedules</c>, <c>pipeline_webhooks</c> and <c>agent_feedback</c>; K's project-scope artifacts; and the
/// <c>events</c> that name one of those runs, schedules or webhooks. <c>stage_executions</c>, <c>outcome_scores</c> and
/// <c>webhook_deliveries</c> have no <c>project_id</c>: they follow their run or webhook. Last, the pair is recorded in
/// <c>engine_project_moves</c>. A recorded pair is skipped, so the move is idempotent; P's SDLC data is untouched.
/// </summary>
public static class EngineProjectMoveRunner
{
    /// <summary>The transaction-scoped advisory lock every pair's move takes (several replicas may start at once).</summary>
    public const long LockKey = 0x7465_7672_0444;

    /// <summary>The official packs' scopes from the registry: every pack but the SDLC, with its valid definitions.</summary>
    public static IReadOnlyList<OfficialPackScope> ScopesFrom(PipelineRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return [.. registry.Definitions
            .Where(d => d.Definition is not null && !string.Equals(d.PackId, SdlcPack.PackId, StringComparison.Ordinal))
            .GroupBy(d => d.PackId, StringComparer.Ordinal)
            .Select(g => new OfficialPackScope(
                g.Key,
                [.. g.Select(d => d.Definition!.Pipeline).Distinct(StringComparer.Ordinal)],
                [.. g.SelectMany(d => d.Definition!.Artifacts).Where(a => a.Scope == ArtifactScope.Project).Select(a => a.Key).Distinct(StringComparer.Ordinal)]))];
    }

    /// <summary>
    /// Moves every pair not yet moved; returns the moves made (none on a second run). A pair already moved whose SDLC
    /// project has K's rows again (written by a replica still on the old version) has them re-pointed into its recorded
    /// engine project, in its own transaction under the same lock; that isn't a new move.
    /// </summary>
    public static async Task<IReadOnlyList<EngineProjectMove>> RunAsync(
        TevrinDbContext db, IReadOnlyList<OfficialPackScope> scopes, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(scopes);
        var packs = await db.Packs.AsNoTracking()
            .Where(p => p.Kind == PackKind.Official && p.Slug != null)
            .ToListAsync(cancellationToken);
        var moves = new List<EngineProjectMove>();
        foreach (var scope in scopes)
        {
            if (packs.FirstOrDefault(p => string.Equals(p.Slug, scope.PackId, StringComparison.OrdinalIgnoreCase)) is not { } pack)
            {
                continue;
            }

            foreach (var sourceId in await SourcesAsync(db, pack.Id, scope, cancellationToken))
            {
                if (await MoveAsync(db, sourceId, pack, scope, now, cancellationToken) is { } move)
                {
                    moves.Add(move);
                }
            }
        }

        return moves;
    }

    /// <summary>The SDLC projects with something of <paramref name="scope"/>'s pipelines, moved for the pack or not.</summary>
    private static Task<List<Guid>> SourcesAsync(TevrinDbContext db, Guid packId, OfficialPackScope scope, CancellationToken cancellationToken)
    {
        var pipelines = scope.PipelineIds.ToList();
        var keys = scope.ProjectArtifactKeys.ToList();
        return db.Projects.AsNoTracking()
            .Where(p => p.Kind == ProjectKind.Sdlc)
            .Where(p => db.PipelineRuns.Any(r => r.ProjectId == p.Id && pipelines.Contains(r.PipelineId))
                || db.PipelineSchedules.Any(s => s.ProjectId == p.Id && pipelines.Contains(s.PipelineId))
                || db.PipelineWebhooks.Any(w => w.ProjectId == p.Id && pipelines.Contains(w.PipelineId))
                || db.AgentFeedback.Any(f => f.ProjectId == p.Id && pipelines.Contains(f.PipelineId))
                || db.Artifacts.Any(a => a.ProjectId == p.Id && a.Scope == ArtifactScope.Project && keys.Contains(a.Type)))
            .OrderBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
    }

    private static async Task<EngineProjectMove?> MoveAsync(
        TevrinDbContext db, Guid sourceId, PackRecord pack, OfficialPackScope scope, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey})", cancellationToken);
        var source = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == sourceId, cancellationToken);
        if (source is null)
        {
            return null;
        }

        // Already moved: catch up rows of K written on P since (idempotent), into the recorded engine project.
        if (await db.EngineProjectMoves.AsNoTracking().FirstOrDefaultAsync(m => m.SourceProjectId == sourceId && m.PackId == pack.Id, cancellationToken) is { } recorded)
        {
            await RepointAsync(db, sourceId, recorded.EngineProjectId, scope, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var engine = await AddEngineProjectAsync(db, source, pack, now, cancellationToken);
        var move = new EngineProjectMove { SourceProjectId = sourceId, PackId = pack.Id, EngineProjectId = engine.Id, MovedAt = now };
        db.EngineProjectMoves.Add(move);
        await db.SaveChangesAsync(cancellationToken);

        await RepointAsync(db, sourceId, engine.Id, scope, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return move;
    }

    /// <summary>§4.102 step 1: the engine project, with P's members, roles, LLM and notification settings.</summary>
    private static async Task<Project> AddEngineProjectAsync(TevrinDbContext db, Project source, PackRecord pack, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var engine = new Project
        {
            Kind = ProjectKind.Engine,
            PackId = pack.Id,
            Name = EngineProjectRules.MovedProjectName(source.Name, pack.Title),
            // FR-614: the Build project's approval mode is on its run.
            DefaultApprovalMode = (await db.ReadStateAsync(source.Id, cancellationToken))?.ApprovalMode ?? ProjectDefaults.Mode,
            TokenBudget = source.TokenBudget,
            CreatedAt = now,
            UpdatedAt = now,
        };
        engine.Slug = await ProjectSlugs.UniqueAsync(db, engine.Name, engine.Id, cancellationToken);
        db.Projects.Add(engine);

        var members = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == source.Id).ToListAsync(cancellationToken);
        db.ProjectMembers.AddRange(members.Select(m => new ProjectMembership { ProjectId = engine.Id, UserId = m.UserId, Role = m.Role, CreatedAt = now }));

        if (await db.ProjectLlmSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ProjectId == source.Id, cancellationToken) is { } llm)
        {
            db.ProjectLlmSettings.Add(new ProjectLlmSettings
            {
                ProjectId = engine.Id,
                Provider = llm.Provider,
                DefaultModel = llm.DefaultModel,
                ModelsByAgent = new Dictionary<string, Engine.Domain.Agents.LlmChoice>(StringComparer.Ordinal), // FR-608: no Build agents
                CredentialId = llm.CredentialId,
                BoundByUserId = llm.BoundByUserId,
            });
        }

        var notifications = await db.ProjectNotificationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ProjectId == source.Id, cancellationToken);
        db.ProjectNotificationSettings.Add(new ProjectNotificationSettings { ProjectId = engine.Id, Channels = [.. notifications?.Channels ?? []] });

        db.AddEvent(
            EventTypes.ProjectCreated,
            engine.Id,
            new { projectId = engine.Id, name = engine.Name, actor = SystemActor.Name, kind = "engine", packId = pack.Slug, movedFrom = source.Id },
            SystemActor.Name,
            now);
        return engine;
    }

    /// <summary>§4.102 step 2: re-point K's rows from P to the engine project, by <c>project_id</c>; ids don't change.</summary>
    private static async Task RepointAsync(TevrinDbContext db, Guid sourceId, Guid engineId, OfficialPackScope scope, CancellationToken cancellationToken)
    {
        var pipelines = scope.PipelineIds.ToList();
        var keys = scope.ProjectArtifactKeys.ToList();
        var runIds = await db.PipelineRuns.Where(r => r.ProjectId == sourceId && pipelines.Contains(r.PipelineId)).Select(r => r.Id).ToListAsync(cancellationToken);
        var scheduleIds = await db.PipelineSchedules.Where(s => s.ProjectId == sourceId && pipelines.Contains(s.PipelineId)).Select(s => s.Id).ToListAsync(cancellationToken);
        var webhookIds = await db.PipelineWebhooks.Where(w => w.ProjectId == sourceId && pipelines.Contains(w.PipelineId)).Select(w => w.Id).ToListAsync(cancellationToken);
        var gateIds = await db.ApprovalGates
            .Where(g => g.ProjectId == sourceId && g.PipelineRunId != null && runIds.Contains(g.PipelineRunId.Value))
            .Select(g => g.Id)
            .ToListAsync(cancellationToken);

        await db.PipelineRuns.Where(r => runIds.Contains(r.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ProjectId, engineId), cancellationToken);
        await db.Artifacts
            .Where(a => a.ProjectId == sourceId
                && ((a.PipelineRunId != null && runIds.Contains(a.PipelineRunId.Value)) || (a.Scope == ArtifactScope.Project && keys.Contains(a.Type))))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ProjectId, engineId), cancellationToken);
        await db.ApprovalGates.Where(g => gateIds.Contains(g.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.ProjectId, engineId), cancellationToken);
        await db.AgentRuns.Where(r => r.ProjectId == sourceId && r.PipelineRunId != null && runIds.Contains(r.PipelineRunId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ProjectId, engineId), cancellationToken);
        await db.StateTransitions.Where(t => t.ProjectId == sourceId && t.PipelineRunId != null && runIds.Contains(t.PipelineRunId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ProjectId, engineId), cancellationToken);
        await db.PipelineSchedules.Where(s => scheduleIds.Contains(s.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProjectId, engineId), cancellationToken);
        await db.PipelineWebhooks.Where(w => webhookIds.Contains(w.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(w => w.ProjectId, engineId), cancellationToken);
        await db.AgentFeedback.Where(f => f.ProjectId == sourceId && pipelines.Contains(f.PipelineId))
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.ProjectId, engineId), cancellationToken);

        // Jobs and events name their run, schedule, webhook or gate in their JSON payload (camelCase ids, lowercase "D" form).
        var runs = runIds.Select(Text).ToArray();
        var schedules = scheduleIds.Select(Text).ToArray();
        var webhooks = webhookIds.Select(Text).ToArray();
        var gates = gateIds.Select(Text).ToArray();
        // Events first: a gate decision names only its gate (gateId), so gates count too.
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE events SET project_id = {engineId}
            WHERE project_id = {sourceId}
              AND (payload->>'runId' = ANY({runs}) OR payload->>'pipelineRunId' = ANY({runs}) OR payload->>'gateId' = ANY({gates})
                OR payload->>'scheduleId' = ANY({schedules}) OR payload->>'webhookId' = ANY({webhooks}))
            """,
            cancellationToken);

        // Queued notifications name their source (a gate, or an event now in the engine project) as sourceId, and carry
        // the project id in their payload too (NotificationJobPayload, camelCase).
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE jobs SET project_id = {engineId},
                payload = CASE WHEN type = {EngineJobTypes.Notification} AND payload ? 'projectId'
                    THEN jsonb_set(payload, {ProjectIdPath}, to_jsonb({engineId}::text)) ELSE payload END
            WHERE project_id = {sourceId}
              AND (payload->>'runId' = ANY({runs}) OR payload->>'scheduleId' = ANY({schedules}) OR payload->>'gateId' = ANY({gates})
                OR (type = {EngineJobTypes.Notification} AND (payload->>'sourceId' = ANY({gates})
                    OR payload->>'sourceId' IN (SELECT e.id::text FROM events e WHERE e.project_id = {engineId}))))
            """,
            cancellationToken);
    }

    private static readonly string[] ProjectIdPath = ["projectId"];

    private static string Text(Guid id) => id.ToString("D");
}

/// <summary>
/// FR-444: the move at start-up, after migrations (skipped while any is pending) and before the job worker (hosted
/// services start in order; this one finishes in <see cref="StartAsync"/>), so no job of a moved run runs under the old
/// project. Failures are logged and never stop the API; the next start tries the pairs not yet recorded.
/// </summary>
public sealed partial class EngineProjectMoveService(
    IServiceScopeFactory scopes, TimeProvider time, ILogger<EngineProjectMoveService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (scope.ServiceProvider.GetService<PipelineRegistryHost>() is not { Registry: { } registry })
            {
                return;
            }

            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
            {
                return;
            }

            foreach (var move in await EngineProjectMoveRunner.RunAsync(db, EngineProjectMoveRunner.ScopesFrom(registry), time.GetUtcNow(), cancellationToken))
            {
                LogMoved(logger, move.SourceProjectId, move.PackId, move.EngineProjectId);
            }
        }
        catch (Exception ex) when (ex is DbUpdateException or Npgsql.NpgsqlException or InvalidOperationException)
        {
            LogFailed(logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "FR-444: moved project {SourceProjectId}'s runs of pack {PackId} into engine project {EngineProjectId}")]
    private static partial void LogMoved(ILogger logger, Guid sourceProjectId, Guid packId, Guid engineProjectId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The move of non-SDLC runs into engine projects failed; it runs again on the next start")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
