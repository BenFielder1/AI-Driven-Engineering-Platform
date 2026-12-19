using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Infrastructure.Persistence;

/// <summary>The SDLC pipeline definition a new run is pinned to: the registry's current, valid <c>sdlc</c> definition.</summary>
public static class SdlcRunDefinition
{
    /// <summary>The current SDLC definition; throws when the registry couldn't load a valid one (readiness is then
    /// unhealthy, FR-290, and no run may be written without a definition to pin it to).</summary>
    public static LoadedPipelineDefinition Current(PipelineRegistryHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.GetRegistry().TryGet(SdlcPack.PipelineId, out var loaded)
            ? loaded
            : throw new InvalidOperationException($"The '{SdlcPack.PipelineId}' pipeline definition is not registered or not valid; pipeline runs can't be written.");
    }
}

/// <summary>FR-614, FR-615: a Build project has no pipeline run for its current release version, so it can't be moved.</summary>
public sealed class BuildRunMissingException(Guid projectId)
    : InvalidOperationException($"Build project {projectId} has no pipeline run for its current release version.")
{
    public Guid ProjectId { get; } = projectId;
}

/// <summary>
/// FR-614 (1.1.0): a Build project's state is its current pipeline run (<see cref="BuildState"/>), the run of the project's
/// current release version. These are the run's reads and the two moves that create or end runs:
/// <list type="bullet">
/// <item><see cref="StateAsync(TevrinDbContext, Project, CancellationToken)"/>: the current run, tracked, so a move changes it
/// in the caller's unit of work and its <c>xmin</c> guards the save (409 <c>CONFLICT</c>).</item>
/// <item><see cref="StartAsync"/>: a new project's or a new version's run, pinned to the current SDLC definition (FR-277);
/// the project's other open runs end first (<see cref="CloseSupersededAsync"/>).</item>
/// </list>
/// FR-614 removed the dual write (<c>PipelineRunSyncInterceptor</c>) and its lazy backfill: nothing copies state between
/// <c>projects</c> and <c>pipeline_runs</c> any more. A Build project without a run is reported at start-up
/// (<c>BuildRunsStartupCheck</c>, FR-615).
/// </summary>
public static class BuildRuns
{
    /// <summary>The project's current Build state (its current run, tracked); throws <see cref="BuildRunMissingException"/>
    /// (409 <c>INVALID_STATE</c> on a request) when the project has no run, a data error the start-up check reports (FR-615).</summary>
    public static async Task<BuildState> StateAsync(this TevrinDbContext db, Project project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        return await db.FindStateAsync(project.Id, project.CurrentReleaseVersionId, cancellationToken)
            ?? throw new BuildRunMissingException(project.Id);
    }

    /// <summary>The current Build state of project <paramref name="projectId"/> (tracked), or <c>null</c> when the project
    /// doesn't exist or has no run.</summary>
    public static Task<BuildState?> FindStateAsync(this TevrinDbContext db, Guid projectId, CancellationToken cancellationToken) =>
        db.FindStateAsync(projectId, null, cancellationToken);

    /// <summary>The current Build state of project <paramref name="projectId"/>, read without tracking (a snapshot for a
    /// read-only check), or <c>null</c>.</summary>
    public static async Task<BuildState?> ReadStateAsync(this TevrinDbContext db, Guid projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var versionId = await db.CurrentReleaseVersionIdAsync(projectId, cancellationToken);
        if (versionId is not { } subject)
        {
            return null;
        }

        var run = await db.PipelineRuns.AsNoTracking()
            .FirstOrDefaultAsync(r => r.PipelineId == SdlcPack.PipelineId && r.SubjectId == subject, cancellationToken);
        return run is null ? null : new BuildState(run);
    }

    private static async Task<BuildState?> FindStateAsync(this TevrinDbContext db, Guid projectId, Guid? knownVersionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var versionId = knownVersionId ?? Tracked(db, projectId) ?? await db.CurrentReleaseVersionIdAsync(projectId, cancellationToken);
        if (versionId is not { } subject)
        {
            return null;
        }

        // A run started in this unit of work (a new project or version) isn't stored yet.
        var run = db.PipelineRuns.Local.FirstOrDefault(r => r.PipelineId == SdlcPack.PipelineId && r.SubjectId == subject)
            ?? await db.PipelineRuns.FirstOrDefaultAsync(r => r.PipelineId == SdlcPack.PipelineId && r.SubjectId == subject, cancellationToken);
        return run is null ? null : new BuildState(run);
    }

    /// <summary>
    /// FR-614, FR-29: makes the next save carry the run's <c>xmin</c>, so a phase, status or checkpoint change committed on
    /// the run after <paramref name="state"/> was read fails that save with a concurrency conflict (409 <c>CONFLICT</c>, a
    /// transient job failure) instead of committing work checked against a state that no longer holds. The run must be
    /// tracked (<see cref="StateAsync"/> or <see cref="FindStateAsync(TevrinDbContext, Guid, CancellationToken)"/>).
    /// </summary>
    public static void GuardState(this TevrinDbContext db, BuildState state)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(state);
        var entry = db.Entry(state.Run);
        if (entry.State == EntityState.Unchanged)
        {
            entry.Property(r => r.Checkpoint).IsModified = true; // same value; the UPDATE's WHERE checks xmin
        }
    }

    private static Guid? Tracked(TevrinDbContext db, Guid projectId) =>
        db.Projects.Local.FirstOrDefault(p => p.Id == projectId)?.CurrentReleaseVersionId;

    /// <summary>
    /// The SDLC runs that hold their project's state, as a query for projections and filters (untracked): the run of each
    /// project's current release version, by the same rule as <see cref="ReleaseVersionQueries.CurrentReleaseVersionIdAsync"/>
    /// (<c>current_release_version_id</c>, or the project's newest version when it is null). M128's copy and the
    /// rollback and roll-forward scripts (<c>deploy/scripts/*-1.1.0-state.sql</c>) use the same rule in SQL.
    /// </summary>
    public static IQueryable<PipelineRun> CurrentRuns(this TevrinDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.PipelineRuns.AsNoTracking().Where(r => r.PipelineId == SdlcPack.PipelineId
            && db.Projects.Any(p => p.Id == r.ProjectId
                && (p.CurrentReleaseVersionId ?? db.ReleaseVersions
                    .Where(v => v.ProjectId == p.Id)
                    .OrderByDescending(v => v.CreatedAt)
                    .ThenByDescending(v => v.Id)
                    .Select(v => (Guid?)v.Id)
                    .FirstOrDefault()) == r.SubjectId));
    }

    /// <summary>
    /// D-0.7.0-10: starts the run of release version <paramref name="versionId"/> at <paramref name="state"/>, pinned to
    /// <paramref name="sdlc"/> (stored first, FR-277), in the caller's unit of work (saved with it). For an existing project
    /// the project's other open runs end first with their version's final state (their own statement, so the partial unique
    /// index never sees two open runs), and tracked copies of them are detached (the statement changed their <c>xmin</c>).
    /// </summary>
    public static async Task<BuildState> StartAsync(
        TevrinDbContext db,
        LoadedPipelineDefinition sdlc,
        Guid projectId,
        Guid versionId,
        bool projectAdded,
        LifecycleState state,
        ApprovalMode approvalMode,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(sdlc);
        ArgumentNullException.ThrowIfNull(state);
        await StoredDefinitions.StoreAsync(db, sdlc, now, cancellationToken);
        if (!projectAdded)
        {
            foreach (var stale in db.ChangeTracker.Entries<PipelineRun>()
                         .Where(e => e.State != EntityState.Added && e.Entity.PipelineId == SdlcPack.PipelineId
                             && e.Entity.ProjectId == projectId && e.Entity.SubjectId != versionId)
                         .ToList())
            {
                stale.State = EntityState.Detached;
            }

            await CloseSupersededAsync(db, sdlc, projectId, versionId, now, cancellationToken);
            await StageExecutionWriter.CloseEndedAsync(db, projectId, now, cancellationToken);
        }

        var run = new PipelineRun
        {
            ProjectId = projectId,
            PipelineId = SdlcPack.PipelineId,
            DefinitionHash = sdlc.Hash!,
            SubjectId = versionId,
            ApprovalMode = approvalMode,
            Iterations = new Dictionary<string, int>(StringComparer.Ordinal) { [BuildState.ReviewKey] = 0 },
            StartedAt = now,
        };
        var build = new BuildState(run);
        build.MoveTo(state, sdlc.Definition!, now);
        db.PipelineRuns.Add(run);
        return build;
    }

    /// <summary>
    /// D-0.7.0-10: ends every open run of project <paramref name="projectId"/> for a version other than
    /// <paramref name="keepVersionId"/> <c>completed</c>, with the final state of a released version: stage
    /// <c>release</c>, pack status <c>released</c>, the last checkpoint its transitions reached. A version is only superseded
    /// once it was released (FR-60), so this is that version's final state.
    /// </summary>
    public static Task<int> CloseSupersededAsync(
        TevrinDbContext db, LoadedPipelineDefinition sdlc, Guid projectId, Guid keepVersionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(sdlc);
        var definition = sdlc.Definition!;
        var pipeline = definition.Pipeline;
        var releaseStage = Phase.Release.ToWire();
        var releasedStatus = ProjectStatus.Released.ToWire();
        var releasedGeneric = PipelineRunRules.StoredStatus(definition, releasedStatus).ToWire();
        return db.Database.ExecuteSqlAsync(
            $"""
            UPDATE pipeline_runs r
            SET status = {releasedGeneric}, completed_at = COALESCE(r.completed_at, v.released_at, {now}),
                current_stage = {releaseStage}, pack_status = {releasedStatus},
                checkpoint = COALESCE((SELECT max(t.checkpoint) FROM state_transitions t WHERE t.release_version_id = r.subject_id), r.checkpoint)
            FROM release_versions v
            WHERE v.id = r.subject_id AND r.pipeline_id = {pipeline} AND r.project_id = {projectId}
              AND r.status NOT IN ('completed', 'failed', 'cancelled')
              AND r.subject_id <> {keepVersionId}
            """,
            cancellationToken);
    }

    /// <summary>FR-615: Build projects with no run for their current release version (at most <paramref name="limit"/> ids,
    /// oldest first), and how many there are.</summary>
    public static async Task<(int Count, IReadOnlyList<Guid> Ids)> WithoutRunAsync(TevrinDbContext db, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var runs = db.CurrentRuns();
        var query = db.Projects.AsNoTracking()
            .Where(p => p.Kind == ProjectKind.Sdlc && !runs.Any(r => r.ProjectId == p.Id));
        var count = await query.CountAsync(cancellationToken);
        var ids = count == 0 ? [] : await query.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).Select(p => p.Id).Take(limit).ToListAsync(cancellationToken);
        return (count, ids);
    }
}

/// <summary>
/// FR-292, FR-297, as part of the <c>SaveChanges</c> of the change it follows: new transitions, gates, agent runs and
/// artifacts of a release version get that version's SDLC run (<c>pipeline_run_id</c>), and each new transition that enters a
/// stage records the run's stage execution. It links and records only: it never reads or writes a project's state, and never
/// creates a run (FR-614; runs start explicitly, <see cref="BuildRuns.StartAsync"/>). Runs after
/// <see cref="ReleaseVersionStampingInterceptor"/>, which fills the release versions this reads. Synchronous
/// <c>SaveChanges</c> isn't supported for saves that add linked rows (no caller uses one).
/// </summary>
public sealed class PipelineRunLinkInterceptor(TimeProvider time) : SaveChangesInterceptor
{
    private const string RunIdProperty = "PipelineRunId";

    private static readonly Type[] Linked = [typeof(StateTransition), typeof(ApprovalGate), typeof(AgentRun), typeof(Artifact)];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is TevrinDbContext db && (Unlinked(db).Count > 0 || EndedRuns(db).Count > 0))
        {
            throw new NotSupportedException(
                "Saves that add transitions, gates, agent runs or artifacts, or end a run, must use SaveChangesAsync (pipeline runs, FR-292).");
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is TevrinDbContext db)
        {
            await LinkAsync(db, time.GetUtcNow(), cancellationToken);
        }

        return result;
    }

    private static List<EntityEntry> Unlinked(TevrinDbContext db) =>
        [.. db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added && Linked.Contains(e.Metadata.ClrType) && e.Property(RunIdProperty).CurrentValue is null)];

    /// <summary>SDLC runs that end in this save (added final, or their status changed to a final one).</summary>
    private static List<PipelineRun> EndedRuns(TevrinDbContext db) =>
        [.. db.ChangeTracker.Entries<PipelineRun>()
            .Where(e => e.Entity.PipelineId == SdlcPack.PipelineId && PipelineRunRules.IsFinal(e.Entity.Status)
                && (e.State == EntityState.Added || (e.State == EntityState.Modified && e.Property(r => r.Status).IsModified)))
            .Select(e => e.Entity)];

    private static async Task LinkAsync(TevrinDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var runIds = new Dictionary<Guid, Guid?>();
        foreach (var entry in Unlinked(db))
        {
            if (entry.Property("ReleaseVersionId").CurrentValue is not Guid versionId || versionId == Guid.Empty)
            {
                continue;
            }

            if (!runIds.TryGetValue(versionId, out var runId))
            {
                runId = db.PipelineRuns.Local.FirstOrDefault(r => r.PipelineId == SdlcPack.PipelineId && r.SubjectId == versionId)?.Id
                    ?? await db.PipelineRuns.AsNoTracking()
                        .Where(r => r.PipelineId == SdlcPack.PipelineId && r.SubjectId == versionId)
                        .Select(r => (Guid?)r.Id)
                        .FirstOrDefaultAsync(cancellationToken);
                runIds[versionId] = runId;
            }

            if (runId is not null)
            {
                entry.Property(RunIdProperty).CurrentValue = runId;
            }
        }

        await RecordStageExecutionsAsync(db, now, cancellationToken);
    }

    /// <summary>
    /// FR-297, D-0.7.0-32: stage executions in this save, after the links are set. Each new transition that enters a stage
    /// (<see cref="StageExecutionRules.IsEntry"/>) closes its run's open execution with the transition's kind and opens one for
    /// the stage it enters, at the transition's checkpoint and time (in the order the transitions were added). An SDLC run
    /// that ends in this save closes its open execution with its final status.
    /// </summary>
    private static async Task RecordStageExecutionsAsync(TevrinDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var transitions = db.ChangeTracker.Entries<StateTransition>()
            .Where(e => e.State == EntityState.Added && e.Entity.PipelineRunId is not null)
            .Select(e => e.Entity)
            .OrderBy(t => t.CreatedAt)
            .ToList();
        foreach (var transition in transitions)
        {
            var from = transition.FromPhase?.ToWire();
            var to = transition.ToPhase.ToWire();
            if (StageExecutionRules.IsEntry(from, to, transition.Kind))
            {
                await StageExecutionWriter.EnterAsync(
                    db,
                    transition.PipelineRunId!.Value,
                    to,
                    transition.Checkpoint,
                    StageExecutionRules.LeavingOutcome(from, transition.Kind),
                    transition.CreatedAt,
                    cancellationToken);
            }
        }

        foreach (var run in EndedRuns(db))
        {
            await StageExecutionWriter.EndAsync(db, run.Id, run.Status, run.CompletedAt ?? now, cancellationToken);
        }
    }
}
