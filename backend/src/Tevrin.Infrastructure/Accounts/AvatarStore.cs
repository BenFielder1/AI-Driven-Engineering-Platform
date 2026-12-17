using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Accounts;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Infrastructure.Accounts;

/// <summary>A stored profile picture: its bytes (a <see cref="AvatarRules.ContentType"/>) and content hash.</summary>
public sealed record StoredAvatar(byte[] Content, string ContentHash);

/// <summary>
/// FR-589, D-1.1.0-22: where profile pictures are kept, behind one interface so the store can change (an object store)
/// without touching the endpoints. One picture per user; a picture is found by its content hash.
/// </summary>
public interface IAvatarStore
{
    /// <summary>The content hash of <paramref name="userId"/>'s picture, or <see langword="null"/> without one.</summary>
    Task<string?> FindHashAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The picture stored under <paramref name="contentHash"/>, or <see langword="null"/>.</summary>
    Task<StoredAvatar?> FindByHashAsync(string contentHash, CancellationToken cancellationToken);

    /// <summary>Stores (or replaces) <paramref name="userId"/>'s picture.</summary>
    Task SaveAsync(Guid userId, StoredAvatar avatar, CancellationToken cancellationToken);

    /// <summary>Removes <paramref name="userId"/>'s picture; nothing happens without one.</summary>
    Task DeleteAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>FR-589: <see cref="IAvatarStore"/> on the <c>user_avatars</c> table (bytea, ≤ 100 KB a row).</summary>
public sealed class DatabaseAvatarStore(TevrinDbContext db, TimeProvider time) : IAvatarStore
{
    public Task<string?> FindHashAsync(Guid userId, CancellationToken cancellationToken) =>
        db.UserAvatars.AsNoTracking().Where(a => a.UserId == userId).Select(a => a.ContentHash).FirstOrDefaultAsync(cancellationToken);

    public async Task<StoredAvatar?> FindByHashAsync(string contentHash, CancellationToken cancellationToken)
    {
        var found = await db.UserAvatars.AsNoTracking()
            .Where(a => a.ContentHash == contentHash)
            .Select(a => new { a.Content, a.ContentHash })
            .FirstOrDefaultAsync(cancellationToken);
        return found is null ? null : new StoredAvatar(found.Content, found.ContentHash);
    }

    public async Task SaveAsync(Guid userId, StoredAvatar avatar, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(avatar);
        var now = time.GetUtcNow();

        // One statement, so two uploads of the same user at once leave one row (the last one).
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO user_avatars (user_id, content, content_hash, updated_at)
            VALUES ({userId}, {avatar.Content}, {avatar.ContentHash}, {now})
            ON CONFLICT (user_id) DO UPDATE SET content = EXCLUDED.content, content_hash = EXCLUDED.content_hash, updated_at = EXCLUDED.updated_at
            """,
            cancellationToken);
    }

    public Task DeleteAsync(Guid userId, CancellationToken cancellationToken) =>
        db.UserAvatars.Where(a => a.UserId == userId).ExecuteDeleteAsync(cancellationToken);
}
