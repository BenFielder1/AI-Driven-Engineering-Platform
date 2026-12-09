using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Runs;

namespace Tevrin.Platform.Runs;

/// <summary>
/// FR-490, FR-493, FR-500 (1.0.0, M103): reading an app's runs and workspaces. Every read is scoped to the app's
/// workspaces, so a run of another app (or of no app) is never found: the consumer API's run routes answer 404 for it.
/// Lists are newest first with a cursor: the last run id of the page (run ids are UUIDv7, ordered by their start).
/// </summary>
public sealed class AppRunQueries(TevrinDbContext db)
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 200;

    /// <summary>FR-490: the slug of the run's pack when the run is in one of the app's workspaces; else <c>null</c>.</summary>
    public Task<string?> FindPackSlugAsync(Guid appId, Guid runId, CancellationToken cancellationToken) =>
        (from r in db.PipelineRuns.AsNoTracking()
         where r.Id == runId
         join w in db.AppWorkspaces.AsNoTracking() on r.ProjectId equals w.ProjectId
         where w.AppId == appId
         join p in db.Packs.AsNoTracking() on w.PackId equals p.Id
         select p.Slug)
        .FirstOrDefaultAsync(cancellationToken);

    /// <summary>The run when it is in one of the app's workspaces.</summary>
    public async Task<AppRunView?> FindAsync(Guid appId, Guid runId, CancellationToken cancellationToken) =>
        (await Query(appId).Where(r => r.Id == runId).ToListAsync(cancellationToken)).Select(ToView).FirstOrDefault();

    /// <summary>FR-493, FR-500: a page of the app's runs matching <paramref name="filter"/>, newest first.</summary>
    public async Task<AppRunPage> ListAsync(Guid appId, AppRunFilter filter, Guid? after, int size, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = Query(appId);
        if (filter.PackId is { } packId)
        {
            query = query.Where(r => r.PackId == packId);
        }

        if (filter.Subject is { } subject)
        {
            query = query.Where(r => r.Subject == subject);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(r => r.Status == status);
        }

        if (filter.Pipeline is { } pipeline)
        {
            query = query.Where(r => (r.Official ? r.PipelineKey : r.Slug + "." + r.PipelineKey) == pipeline);
        }

        if (filter.Version is { } version)
        {
            query = query.Where(r => r.Version == version);
        }

        if (filter.From is { } from)
        {
            query = query.Where(r => r.StartedAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(r => r.StartedAt < to);
        }

        if (after is { } cursor)
        {
            query = query.Where(r => r.Id.CompareTo(cursor) < 0);
        }

        var rows = await query.OrderByDescending(r => r.Id).Take(size + 1).ToListAsync(cancellationToken);
        var items = rows.Take(size).Select(ToView).ToList();
        return new AppRunPage(items, rows.Count > size ? items[^1].Id.ToString() : null);
    }

    /// <summary>§4.113: the app's active runs, today's (UTC) starts, for the quota rules (no new workspace).</summary>
    public async Task<AppRunCounts> CountsAsync(Guid appId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var dayStart = AppRunRules.StartOfUtcDay(now);
        var runs = from r in db.PipelineRuns.AsNoTracking()
                   join w in db.AppWorkspaces.AsNoTracking() on r.ProjectId equals w.ProjectId
                   where w.AppId == appId
                   select r;
        var active = await runs.CountAsync(
            r => r.Status != GenericRunStatus.Completed && r.Status != GenericRunStatus.Failed && r.Status != GenericRunStatus.Cancelled,
            cancellationToken);
        // §4.113: today's starts from the app's own counter, not its surviving runs (deleting a workspace removes those).
        var counter = await db.DeveloperApps.AsNoTracking()
            .Where(a => a.Id == appId)
            .Select(a => new { a.RunStartsDay, a.RunStartsThatDay })
            .FirstOrDefaultAsync(cancellationToken);
        var today = counter is not null && counter.RunStartsDay == dayStart ? counter.RunStartsThatDay : 0;
        return new AppRunCounts(active, today, 0, NewWorkspace: false);
    }

    /// <summary>FR-500: the app's workspaces, newest first, with their run counts.</summary>
    public async Task<IReadOnlyList<AppWorkspaceView>> WorkspacesAsync(Guid appId, Guid? workspaceId, CancellationToken cancellationToken) =>
        await (
            from w in db.AppWorkspaces.AsNoTracking()
            where w.AppId == appId && (workspaceId == null || w.Id == workspaceId)
            join p in db.Packs.AsNoTracking() on w.PackId equals p.Id
            join project in db.Projects.AsNoTracking() on w.ProjectId equals project.Id
            orderby w.CreatedAt descending, w.Id descending
            select new AppWorkspaceView(
                w.Id, w.PackId, p.Slug ?? string.Empty, w.Subject, w.ProjectId, project.Name,
                db.PipelineRuns.Count(r => r.ProjectId == w.ProjectId), w.CreatedAt))
            .ToListAsync(cancellationToken);

    private IQueryable<RunRow> Query(Guid appId) =>
        from r in db.PipelineRuns.AsNoTracking()
        join w in db.AppWorkspaces.AsNoTracking() on r.ProjectId equals w.ProjectId
        where w.AppId == appId
        join p in db.Packs.AsNoTracking() on w.PackId equals p.Id
        join v in db.PackVersions.AsNoTracking() on r.PackVersionId equals v.Id into pinned
        from v in pinned.DefaultIfEmpty()
        select new RunRow
        {
            Id = r.Id,
            AppId = w.AppId,
            WorkspaceId = w.Id,
            ProjectId = r.ProjectId,
            PackId = w.PackId,
            Slug = p.Slug ?? string.Empty,
            Official = p.Kind == PackKind.Official,
            PipelineKey = r.PipelineId,
            Version = v == null ? null : v.Version,
            Subject = w.Subject,
            Status = r.Status,
            PackStatus = r.PackStatus,
            CurrentStage = r.CurrentStage,
            Checkpoint = r.Checkpoint,
            ApprovalMode = r.ApprovalMode,
            StartedAt = r.StartedAt,
            CompletedAt = r.CompletedAt,
        };

    private static AppRunView ToView(RunRow r) => new(
        r.Id, r.AppId, r.WorkspaceId, r.ProjectId, r.Slug, AppRunRules.PublicPipelineId(r.Slug, r.Official, r.PipelineKey), r.Version,
        r.Subject, r.Status, r.PackStatus, r.CurrentStage, r.Checkpoint, r.ApprovalMode, r.StartedAt, r.CompletedAt);

    private sealed class RunRow
    {
        public Guid Id { get; init; }

        public Guid AppId { get; init; }

        public Guid WorkspaceId { get; init; }

        public Guid ProjectId { get; init; }

        public Guid PackId { get; init; }

        public string Slug { get; init; } = string.Empty;

        public bool Official { get; init; }

        public string PipelineKey { get; init; } = string.Empty;

        public string? Version { get; init; }

        public string Subject { get; init; } = string.Empty;

        public GenericRunStatus Status { get; init; }

        public string PackStatus { get; init; } = string.Empty;

        public string CurrentStage { get; init; } = string.Empty;

        public int Checkpoint { get; init; }

        public Engine.Domain.Gates.ApprovalMode ApprovalMode { get; init; }

        public DateTimeOffset StartedAt { get; init; }

        public DateTimeOffset? CompletedAt { get; init; }
    }
}
