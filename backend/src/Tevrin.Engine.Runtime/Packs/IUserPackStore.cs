using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// FR-452, FR-463, FR-464 (1.0.0): the host's user packs. Packs and their versions are the host's tables (D-0.7.0-11:
/// projects belong to the host), so the engine reads and writes them through this. A host that registers none runs no
/// user pack (the engine's own tests and the official-pack-only hosts).
/// </summary>
public interface IUserPackStore
{
    /// <summary>The user pack the engine project <paramref name="projectId"/> owns, as it is now; <c>null</c> when the
    /// project doesn't exist or isn't bound to a user pack of its own.</summary>
    Task<UserPackDraft?> FindDraftAsync(Guid projectId, CancellationToken cancellationToken);

    /// <summary>
    /// FR-463: the id of the pack's <c>draft</c> version with <paramref name="contentHash"/>, storing it first when that
    /// hash isn't stored yet. Safe when two starts store the same snapshot at once (the unique draft index decides; both
    /// get the one row). Runs inside the caller's transaction when it has one.
    /// </summary>
    Task<Guid> StoreDraftVersionAsync(Guid packId, string contentHash, string snapshot, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>A stored version's content hash and snapshot, or <c>null</c>.</summary>
    Task<StoredUserPackVersion?> FindVersionAsync(Guid versionId, CancellationToken cancellationToken);
}

/// <summary>A project's user pack: its id, its slug once published (<c>null</c> in the builder) and its components.</summary>
public sealed record UserPackDraft(Guid PackId, string? Slug, UserPackContent Content)
{
    /// <summary>FR-624 (1.1.0): for a project copy of an official pack, that pack's id (e.g. <c>careers</c>): the copy keeps
    /// its pipeline ids and built-ins (<see cref="UserPackRuns.OfficialNames"/>). <c>null</c> for any other pack.</summary>
    public string? CopyOf { get; init; }
}

/// <summary>A stored pack version (<c>pack_versions</c>): its content hash and its snapshot as stored.</summary>
public sealed record StoredUserPackVersion(Guid Id, string ContentHash, string Snapshot);
