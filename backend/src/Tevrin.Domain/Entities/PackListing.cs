namespace Tevrin.Domain.Entities;

/// <summary>FR-480, §4.108 (1.0.0): who may see a listing (wire values <c>public</c>, <c>private</c>).</summary>
public enum PackListingVisibility
{
    /// <summary>Any signed-in user.</summary>
    Public = 0,

    /// <summary>The pack's project members, admins and the invited verified emails (§4.108, M101b).</summary>
    Private = 1,
}

/// <summary>FR-480, FR-481 (1.0.0): a listing's state (wire values <c>listed</c>, <c>unlisted</c>, <c>withdrawn</c>).</summary>
public enum PackListingStatus
{
    /// <summary>Shown in browsing and open to new access requests.</summary>
    Listed = 0,

    /// <summary>Hidden from browsing and from new access requests; existing access keeps working.</summary>
    Unlisted = 1,

    /// <summary>FR-481: hidden everywhere; new runs are refused and every app's access stops. Its Owner may restore it.</summary>
    Withdrawn = 2,
}

/// <summary>
/// FR-480, §5 <c>pack_listings</c> (1.0.0, M101): a pack's one listing. A user pack's is created at its first publish
/// (or by its Owner's first edit); an official pack's by the start-up sync (FR-484). The pipelines, inputs, gates, scope
/// and hosts it shows are derived from the latest published version, never written by the publisher.
/// </summary>
public sealed class PackListing
{
    /// <summary>The longest summary (§3.5 FR-480).</summary>
    public const int SummaryMaxLength = 160;

    /// <summary>The longest Markdown description (§3.5 FR-480).</summary>
    public const int DescriptionMaxLength = 10_000;

    /// <summary>The most tags a listing has (§3.5 FR-480).</summary>
    public const int MaxTags = 5;

    public Guid PackId { get; set; }

    public PackListingVisibility Visibility { get; set; } = PackListingVisibility.Private;

    public PackListingStatus Status { get; set; } = PackListingStatus.Listed;

    public string Summary { get; set; } = string.Empty;

    /// <summary>Markdown, at most 10,000 characters.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Lower-case tags, at most 5 (<c>jsonb</c> array).</summary>
    public IReadOnlyList<string> Tags { get; set; } = [];

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>).</summary>
    public uint RowVersion { get; set; }
}
