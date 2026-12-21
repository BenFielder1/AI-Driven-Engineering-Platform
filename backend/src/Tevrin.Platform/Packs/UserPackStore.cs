using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-452, FR-463, FR-464 (1.0.0): the engine's view of the host's user packs (<c>packs</c>, <c>pack_*</c>,
/// <c>pack_versions</c>). A project runs a user pack only when it is an engine project bound to its own user pack. In the
/// platform so every host that starts or reads runs (the API, the consumer API) registers the same source (FR-489).
/// </summary>
public sealed class UserPackStore(TevrinDbContext db) : IUserPackStore
{
    public async Task<UserPackDraft?> FindDraftAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await db.Packs.AsNoTracking()
            .Where(k => k.Kind == PackKind.User && k.ProjectId == projectId
                && db.Projects.Any(p => p.Id == projectId && p.Kind == ProjectKind.Engine && p.PackId == k.Id))
            .Select(k => new
            {
                k.Id,
                k.Slug,
                CopyOf = db.Packs.Where(o => o.Id == k.OriginPackId && o.Kind == PackKind.Official).Select(o => o.Slug).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken);

        // FR-624 (1.1.0): a project copy of an official pack names its origin, so it keeps that pack's pipeline ids and built-ins.
        return pack is null
            ? null
            : new UserPackDraft(pack.Id, pack.Slug, await UserPackContents.LoadAsync(db, pack.Id, cancellationToken)) { CopyOf = pack.CopyOf };
    }

    public async Task<Guid> StoreDraftVersionAsync(Guid packId, string contentHash, string snapshot, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // FR-463: drafts are unique per (pack, content hash); a concurrent start storing the same snapshot loses quietly and
        // both read the one row.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO pack_versions (id, pack_id, state, version, content_hash, snapshot, created_at)
            VALUES ({Guid.CreateVersion7()}, {packId}, 'draft', NULL, {contentHash}, CAST({snapshot} AS jsonb), {now})
            ON CONFLICT (pack_id, content_hash) WHERE state = 'draft' DO NOTHING
            """,
            cancellationToken);
        return await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == packId && v.ContentHash == contentHash && v.State == PackVersionState.Draft)
            .Select(v => v.Id)
            .FirstAsync(cancellationToken);
    }

    public async Task<StoredUserPackVersion?> FindVersionAsync(Guid versionId, CancellationToken cancellationToken) =>
        await db.PackVersions.AsNoTracking()
            .Where(v => v.Id == versionId)
            .Select(v => new StoredUserPackVersion(v.Id, v.ContentHash, v.Snapshot))
            .FirstOrDefaultAsync(cancellationToken);
}
