using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-452, FR-479: an engine project's own user pack (untracked): 404 <c>NOT_FOUND</c> when the project doesn't exist,
/// 409 <c>PROJECT_KIND_MISMATCH</c> when it isn't an engine project bound to a user pack of its own (an SDLC project, or
/// one on an official pack), as the pack editor answers.
/// </summary>
public static class UserPackOf
{
    public static async Task<Result<PackRecord>> FindAsync(TevrinDbContext db, Guid projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Kind, p.PackId })
            .FirstOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return Result.Failure<PackRecord>(new DomainError(ErrorCodes.NotFound, "The project was not found."));
        }

        var pack = project is { Kind: ProjectKind.Engine, PackId: { } packId }
            ? await db.Packs.AsNoTracking().FirstOrDefaultAsync(k => k.Id == packId && k.Kind == PackKind.User && k.ProjectId == projectId, cancellationToken)
            : null;
        return pack is null
            ? Result.Failure<PackRecord>(new DomainError(ErrorCodes.ProjectKindMismatch, "This project's pack can't be published here."))
            : Result.Success(pack);
    }
}
