namespace Tevrin.Domain.Entities;

/// <summary>§5 (1.0.0): where a pack comes from.</summary>
public enum PackKind
{
    /// <summary>A user's own pack, authored in an engine project (PR 3).</summary>
    User = 0,

    /// <summary>One of the packs Tevrin ships (coach, careers, studio, forecasting, markets); no authoring project.</summary>
    Official = 1,
}

/// <summary>
/// §5 <c>packs</c> (1.0.0, PR 2 decision): a pack an engine or app project runs (named <c>PackRecord</c> because
/// <c>Pack</c> was the 0.7.0–1.0.0 pack projects' namespace). PR 2 has one <see cref="PackKind.Official"/> row per
/// official pack, seeded by the M86 migration, whose <see cref="Slug"/> is the engine pack id the pack registers (e.g.
/// <c>coach</c>). PR 3 adds user packs, each authored in one engine project (<see cref="ProjectId"/>).
/// </summary>
public sealed class PackRecord
{
    public const int TitleMaxLength = 200;

    public const int SlugMaxLength = 100;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public PackKind Kind { get; set; }

    /// <summary>Unique (case-insensitive) when set. For an official pack, its engine pack id.</summary>
    public string? Slug { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>The authoring engine project (user packs); <c>null</c> for official packs. Unique when set.</summary>
    public Guid? ProjectId { get; set; }

    /// <summary>Who created the pack; <c>null</c> for the official packs (seeded by Tevrin, no user).</summary>
    public Guid? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// FR-624, §4.131 (1.1.0): for a project copy, the pack it was copied from (an official pack's <c>packs</c> row, or
    /// from PR 8 a marketplace pack); <c>null</c> for a pack of its own, and after the copy's changes are discarded.
    /// </summary>
    public Guid? OriginPackId { get; set; }

    /// <summary>FR-624: the origin's published version the copy started from; <c>null</c> for an official origin (official
    /// packs have no <c>pack_versions</c>; PR 8 sets it for marketplace packs).</summary>
    public Guid? OriginVersionId { get; set; }

    /// <summary>FR-624: the origin's content hash when the copy was made (for an official pack, the hash of its folder,
    /// <c>OfficialPackCopies</c>). A different current hash means a newer origin exists.</summary>
    public string? OriginContentHash { get; set; }

    /// <summary>FR-624 (1.1.0): the content a project copy started from (its origin's when the copy was made), as JSON
    /// (<c>OfficialPackCopy.WriteBase</c>), so the Pack page tells the copy's own edits from Tevrin's later updates of its
    /// origin; <c>null</c> for every other pack.</summary>
    public string? OriginContent { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint RowVersion { get; set; }
}

/// <summary>
/// FR-444, §4.102 (1.0.0): one move of an SDLC project's runs of an official pack into a new engine project. The pair
/// (<see cref="SourceProjectId"/>, <see cref="PackId"/>) is unique, which makes the move idempotent.
/// </summary>
public sealed class EngineProjectMove
{
    public Guid SourceProjectId { get; set; }

    public Guid PackId { get; set; }

    public Guid EngineProjectId { get; set; }

    public DateTimeOffset MovedAt { get; set; }
}
