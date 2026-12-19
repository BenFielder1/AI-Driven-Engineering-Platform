using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Features.Admin;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-6, FR-62, FR-117, §7.2: the projects list and its KPI row (§6 <c>GET /api/projects</c>, <c>/kpis</c>). FR-440 (1.0.0):
/// both count SDLC projects unless <c>?kind=engine</c>; <c>kind=app</c> lists nothing.
/// </summary>
public static partial class ProjectEndpoints
{
    private static async Task<Ok<PagedResult<ProjectSummaryDto>>> ListProjects(
        ICurrentUser currentUser,
        SystemRoleLookup roles,
        TevrinDbContext db,
        Infrastructure.Stack.IStackCatalog catalog,
        CancellationToken cancellationToken,
        [Range(1, int.MaxValue)] int page = 1,
        [Range(1, ProjectLimits.MaxPageLimit)] int limit = 20,
        [MaxLength(ProjectLimits.SearchMaxLength)] string? search = null,
        [WireEnum(typeof(Phase))] string? phase = null,
        [WireEnum(typeof(ProjectStatus))] string? status = null,
        bool? hasDevelopmentVersion = null,
        [MaxLength(ProjectLimits.PackMaxLength)] string? pack = null,
        [WireEnum(typeof(ProjectSortBy))] string sortBy = "updated",
        [WireEnum(typeof(SortOrder))] string sortOrder = "desc",
        [WireEnum(typeof(ProjectKind))] string? kind = null)
    {
        var userId = currentUser.RequiredUserId;
        var query = await FilteredAsync(db, roles, userId, search, phase, status, hasDevelopmentVersion, pack, kind, cancellationToken);

        var total = await query.CountAsync(cancellationToken);
        var skip = (long)(page - 1) * limit;
        if (skip >= total)
        {
            return TypedResults.Ok(new PagedResult<ProjectSummaryDto>([], page, limit, total));
        }

        var descending = EnumStrings.Parse<SortOrder>(sortOrder) == SortOrder.Desc;
        var ordered = EnumStrings.Parse<ProjectSortBy>(sortBy) switch
        {
            ProjectSortBy.Created => descending ? query.OrderByDescending(p => p.CreatedAt) : query.OrderBy(p => p.CreatedAt),
            ProjectSortBy.Name => descending ? query.OrderByDescending(p => p.Name) : query.OrderBy(p => p.Name),
            _ => descending ? query.OrderByDescending(p => p.UpdatedAt) : query.OrderBy(p => p.UpdatedAt),
        };
        ordered = descending ? ordered.ThenByDescending(p => p.Id) : ordered.ThenBy(p => p.Id);

        var runs = db.CurrentRuns();
        var rows = await ordered
            .Skip((int)skip)
            .Take(limit)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.Slug,
                // FR-614: a Build project's state is on its current run; an engine project has none.
                Run = runs
                    .Where(r => r.ProjectId == p.Id)
                    .Select(r => new { r.CurrentStage, r.PackStatus, r.Checkpoint, r.ApprovalMode })
                    .FirstOrDefault(),
                p.ReleasedVersion,
                p.DevelopmentVersion,
                p.DefaultApprovalMode,
                MyRole = db.ProjectMembers.Where(m => m.ProjectId == p.Id && m.UserId == userId).Select(m => (ProjectRole?)m.Role).FirstOrDefault(),
                p.CreatedAt,
                p.UpdatedAt,
                p.StackPacks,
                p.Kind,
                p.Description,
                Pack = db.Packs.Where(k => k.Id == p.PackId).Select(k => new ProjectPackDto(k.Id, k.Kind, k.Slug, k.Title)).FirstOrDefault(),
                Preset = db.ReleaseVersions
                    .Where(v => v.ProjectId == p.Id)
                    .OrderByDescending(v => v.Id == p.CurrentReleaseVersionId)
                    .ThenByDescending(v => v.CreatedAt)
                    .ThenByDescending(v => v.Id)
                    .Select(v => new { v.PresetId, v.PresetVersion })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var pendingGates = await PendingGateGroupsAsync(db, [.. rows.Select(r => r.Id)], cancellationToken);
        var items = rows.Select(r =>
        {
            var pinned = Stack.RetiredPresets.Describe(catalog, r.Preset?.PresetId, r.Preset?.PresetVersion);
            var state = r.Run is { } run
                ? new ProjectLifecycle(
                    EnumStrings.Parse<Phase>(run.CurrentStage),
                    EnumStrings.Parse<ProjectStatus>(run.PackStatus),
                    run.Checkpoint,
                    run.ApprovalMode,
                    ReviewCycle: 0, // not listed
                    ExtraReviewCycles: 0)
                : new ProjectLifecycle(
                    LifecycleState.Initial.Phase, LifecycleState.Initial.Status, LifecycleState.Initial.Version, r.DefaultApprovalMode ?? ProjectDefaults.Mode, 0, 0);
            return new ProjectSummaryDto(
                r.Id,
                r.Name,
                r.Slug,
                state.Phase,
                state.Status,
                state.Checkpoint,
                r.ReleasedVersion,
                r.DevelopmentVersion,
                state.ApprovalMode,
                r.MyRole,
                r.CreatedAt,
                r.UpdatedAt,
                pinned.PresetId,
                pinned.PresetName,
                pinned.PresetVersion,
                [.. r.StackPacks])
            {
                Kind = r.Kind,
                Description = r.Description,
                Pack = r.Pack,
                PendingGates = ProjectPendingGates.Count(r.Kind, pendingGates[r.Id]),
            };
        }).ToList();
        return TypedResults.Ok(new PagedResult<ProjectSummaryDto>(items, page, limit, total));
    }

    private static async Task<Ok<ProjectKpisDto>> GetProjectKpis(
        ICurrentUser currentUser,
        SystemRoleLookup roles,
        TevrinDbContext db,
        CancellationToken cancellationToken,
        [MaxLength(ProjectLimits.SearchMaxLength)] string? search = null,
        [WireEnum(typeof(Phase))] string? phase = null,
        [WireEnum(typeof(ProjectStatus))] string? status = null,
        bool? hasDevelopmentVersion = null,
        [MaxLength(ProjectLimits.PackMaxLength)] string? pack = null,
        [WireEnum(typeof(ProjectKind))] string? kind = null)
    {
        var query = await FilteredAsync(db, roles, currentUser.RequiredUserId, search, phase, status, hasDevelopmentVersion, pack, kind, cancellationToken);

        // One aggregate query over the filtered projects; the gate count is a correlated subquery per project row in SQL.
        // FR-614: a Build project's status is its current run's pack status; an engine project (no SDLC run) is active.
        var runs = db.CurrentRuns();
        var released = ProjectStatus.Released.ToWire();
        var reviewing = ProjectStatus.Reviewing.ToWire();
        var counts = await query
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Active = g.Count(p => !runs.Any(r => r.ProjectId == p.Id && r.PackStatus == released)),
                InReview = g.Count(p => runs.Any(r => r.ProjectId == p.Id && r.PackStatus == reviewing)),
                Released = g.Count(p => runs.Any(r => r.ProjectId == p.Id && r.PackStatus == released)),
                // FR-445: an SDLC project's gates belong to a release version; an engine project's to its pipeline runs.
                AwaitingGates = g.Sum(p => db.ApprovalGates.Count(gate => gate.ProjectId == p.Id && gate.Status == GateStatus.Pending
                    && (p.Kind == ProjectKind.Sdlc ? gate.ReleaseVersionId != null : gate.PipelineRunId != null))),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return TypedResults.Ok(counts is null
            ? new ProjectKpisDto(0, 0, 0, 0, 0)
            : new ProjectKpisDto(counts.Total, counts.Active, counts.InReview, counts.AwaitingGates, counts.Released));
    }

    /// <summary>
    /// FR-445: the pending gates of the page's projects in one grouped query, by project and by what each gate belongs to
    /// (release version, pipeline run); <see cref="ProjectPendingGates"/> counts them per project kind.
    /// </summary>
    private static async Task<ILookup<Guid, PendingGateGroup>> PendingGateGroupsAsync(TevrinDbContext db, List<Guid> projectIds, CancellationToken cancellationToken)
    {
        var groups = await db.ApprovalGates.AsNoTracking()
            .Where(g => projectIds.Contains(g.ProjectId) && g.Status == GateStatus.Pending && (g.ReleaseVersionId != null || g.PipelineRunId != null))
            .GroupBy(g => new { g.ProjectId, OnReleaseVersion = g.ReleaseVersionId != null, OnPipelineRun = g.PipelineRunId != null })
            .Select(g => new PendingGateGroup(g.Key.ProjectId, g.Key.OnReleaseVersion, g.Key.OnPipelineRun, g.Count()))
            .ToListAsync(cancellationToken);
        return groups.ToLookup(g => g.ProjectId);
    }

    /// <summary>
    /// The projects the caller sees (members; Admins: every project) of one kind (FR-440) matching the list filters — shared by the list and
    /// its KPI row (§7.2) so both count the same projects.
    /// </summary>
    private static async Task<IQueryable<Project>> FilteredAsync(
        TevrinDbContext db,
        SystemRoleLookup roles,
        Guid userId,
        string? search,
        string? phase,
        string? status,
        bool? hasDevelopmentVersion,
        string? pack,
        string? kind,
        CancellationToken cancellationToken)
    {
        var isAdmin = await roles.GetAsync(userId, cancellationToken) == SystemRole.Admin;

        // FR-440: SDLC projects unless ?kind=engine; app projects (a developer app's workspaces) are never listed.
        var wantedKind = kind is null ? ProjectKind.Sdlc : EnumStrings.Parse<ProjectKind>(kind);
        var query = db.Projects.AsNoTracking().Where(p => wantedKind != ProjectKind.App && p.Kind == wantedKind);
        if (!isAdmin)
        {
            query = query.Where(p => db.ProjectMembers.Any(m => m.ProjectId == p.Id && m.UserId == userId));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLike(search.Trim())}%";
            query = query.Where(p => EF.Functions.ILike(p.Name, pattern, "\\"));
        }

        // FR-614: phase and status are a Build project's current run's stage and pack status; a project without an SDLC run
        // (an engine project) is in refinement, active, as its row always was.
        var runs = db.CurrentRuns();
        if (phase is not null)
        {
            var wanted = EnumStrings.Parse<Phase>(phase).ToWire();
            var withoutRun = wanted == LifecycleState.Initial.Phase.ToWire();
            query = query.Where(p => runs.Any(r => r.ProjectId == p.Id && r.CurrentStage == wanted)
                || (withoutRun && !runs.Any(r => r.ProjectId == p.Id)));
        }

        if (status is not null)
        {
            var wanted = EnumStrings.Parse<ProjectStatus>(status).ToWire();
            var withoutRun = wanted == LifecycleState.Initial.Status.ToWire();
            query = query.Where(p => runs.Any(r => r.ProjectId == p.Id && r.PackStatus == wanted)
                || (withoutRun && !runs.Any(r => r.ProjectId == p.Id)));
        }

        // FR-62: the denormalised development_version column keeps this filter (and the badges) cheap.
        if (hasDevelopmentVersion is { } hasDevelopment)
        {
            query = hasDevelopment ? query.Where(p => p.DevelopmentVersion != null) : query.Where(p => p.DevelopmentVersion == null);
        }

        // FR-117, §5: projects whose current version's composition uses the pack (the denormalised, GIN-indexed stack_packs).
        if (!string.IsNullOrWhiteSpace(pack))
        {
            var wanted = pack.Trim();
            query = query.Where(p => p.StackPacks.Contains(wanted));
        }

        return query;
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}
