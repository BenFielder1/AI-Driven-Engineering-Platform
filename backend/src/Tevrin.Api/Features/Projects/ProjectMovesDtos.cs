using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Domain.Access;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-444, FR-447: an engine project an SDLC project's runs of one official pack were moved into (§4.102). <c>packId</c>
/// is the official pack's id (e.g. <c>coach</c>), as <c>POST /api/engine-projects</c> takes it.
/// </summary>
public sealed record MovedProjectDto(Guid Id, string Name, string PackId);

public sealed partial record ProjectDto
{
    /// <summary>
    /// FR-444, FR-447: for an SDLC project, the engine projects its non-SDLC runs were moved into that the caller can
    /// see (a member, or an Admin), by name; empty for other projects and when nothing was moved.
    /// </summary>
    public required IReadOnlyList<MovedProjectDto> MovedTo { get; init; }
}

/// <summary>FR-444, FR-447: reads <c>engine_project_moves</c> for the project DTO.</summary>
internal static class ProjectMoves
{
    public static async Task<IReadOnlyList<MovedProjectDto>> MovedToAsync(
        TevrinDbContext db, SystemRoleLookup roles, ICurrentUser currentUser, Guid projectId, ProjectKind kind, CancellationToken cancellationToken)
    {
        if (kind != ProjectKind.Sdlc || currentUser.UserId is not { } userId)
        {
            return [];
        }

        var isAdmin = await roles.GetAsync(userId, cancellationToken) == SystemRole.Admin;
        return await db.EngineProjectMoves.AsNoTracking()
            .Where(m => m.SourceProjectId == projectId)
            .Join(db.Projects, m => m.EngineProjectId, p => p.Id, (m, p) => new { m.PackId, Project = p })
            .Where(x => isAdmin || db.ProjectMembers.Any(pm => pm.ProjectId == x.Project.Id && pm.UserId == userId))
            .OrderBy(x => x.Project.Name)
            .ThenBy(x => x.Project.Id)
            .Select(x => new MovedProjectDto(
                x.Project.Id,
                x.Project.Name,
                db.Packs.Where(k => k.Id == x.PackId).Select(k => k.Slug).FirstOrDefault() ?? string.Empty))
            .ToListAsync(cancellationToken);
    }
}
