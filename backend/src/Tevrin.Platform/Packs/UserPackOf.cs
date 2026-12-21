using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-452, FR-479: an engine project's own user pack (untracked): 404 <c>NOT_FOUND</c> when the project doesn't exist,
/// 409 <c>PROJECT_KIND_MISMATCH</c> when it isn't an engine project bound to a user pack of its own (an SDLC project).
/// FR-625 (1.1.0): a project on an official pack, or on a project copy of one, is 409 <c>PACK_NOT_PUBLISHABLE</c> on the
/// publishing paths (<c>publishing</c>: publish, versions, withdraw, restore, listing; export is the editor's), and 409
/// <c>PROJECT_KIND_MISMATCH</c> on the others (invites, app access: §4.131 keeps them as 1.0.0 §4.109 had them).
/// </summary>
public static class UserPackOf
{
    public static async Task<Result<PackRecord>> FindAsync(TevrinDbContext db, Guid projectId, CancellationToken cancellationToken) =>
        await FindAsync(db, projectId, publishing: false, cancellationToken);

    /// <summary>As <see cref="FindAsync(TevrinDbContext, Guid, CancellationToken)"/>; <paramref name="publishing"/>: a
    /// publishing path, where an official pack or a copy of one is <c>PACK_NOT_PUBLISHABLE</c>.</summary>
    public static async Task<Result<PackRecord>> FindAsync(TevrinDbContext db, Guid projectId, bool publishing, CancellationToken cancellationToken)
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
            ? await db.Packs.AsNoTracking()
                .Where(k => k.Id == packId)
                .Select(k => new
                {
                    Pack = k,
                    OfficialOrigin = db.Packs.Any(o => o.Id == k.OriginPackId && o.Kind == PackKind.Official),
                })
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        // FR-625 (1.1.0): an official pack, and a project copy of one, can't be published, listed or exported.
        if (pack is not null && (pack.Pack.Kind == PackKind.Official || pack.OfficialOrigin))
        {
            return Result.Failure<PackRecord>(publishing
                ? NotPublishable()
                : new DomainError(ErrorCodes.ProjectKindMismatch, "This project's pack is an official pack or a copy of one."));
        }

        return pack is null || pack.Pack.Kind != PackKind.User || pack.Pack.ProjectId != projectId
            ? Result.Failure<PackRecord>(new DomainError(ErrorCodes.ProjectKindMismatch, "This project's pack can't be published here."))
            : Result.Success(pack.Pack);
    }

    /// <summary>FR-625: 409 <c>PACK_NOT_PUBLISHABLE</c>.</summary>
    public static DomainError NotPublishable() =>
        new(ErrorCodes.PackNotPublishable, "An official pack and a project copy of one can't be published, listed or exported.");
}
