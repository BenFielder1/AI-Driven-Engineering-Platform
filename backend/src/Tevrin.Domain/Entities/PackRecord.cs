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
