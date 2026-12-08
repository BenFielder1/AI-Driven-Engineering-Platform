using Tevrin.Domain.Entities;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Packs;

/// <summary>Who acts: the signed-in user's id (when there is one) and the actor string audit events record.</summary>
public sealed record PackActor(Guid? UserId, string Actor);

/// <summary>FR-479: a publish request: the version (<c>x.y.z</c>), optional release notes and, on the first publish, the slug.</summary>
public sealed record PackPublishRequest(string? Version, string? Notes, string? Slug);

/// <summary>FR-480: an Owner's listing edit; <see cref="RowVersion"/>, when sent, must be the listing's current token.</summary>
public sealed record PackListingEdit(
    PackListingVisibility Visibility,
    PackListingStatus Status,
    string? Summary,
    string? Description,
    IReadOnlyList<string?>? Tags,
    uint? RowVersion);

/// <summary>FR-479: a published (or withdrawn) version of a pack, as its project's members see it. Drafts aren't listed.</summary>
public sealed record PublishedPackVersion(
    Guid Id,
    string Version,
    PackVersionState State,
    string ContentHash,
    string? Notes,
    Guid? PublishedBy,
    string? PublishedByName,
    DateTimeOffset? PublishedAt);

/// <summary>
/// FR-480: a pack's listing with what the latest published version shows. <see cref="Exists"/> is <c>false</c> before
/// the first publish or edit (the fields are then the defaults a first publish would store); <see cref="Detail"/> is
/// <c>null</c> until a version is published and not withdrawn.
/// </summary>
public sealed record PackListingView(
    Guid PackId,
    string? Slug,
    bool Exists,
    PackListingVisibility Visibility,
    PackListingStatus Status,
    string Summary,
    string Description,
    IReadOnlyList<string> Tags,
    DateTimeOffset? UpdatedAt,
    uint RowVersion,
    string? LatestVersion,
    ListingDetail? Detail);

/// <summary>FR-484: an official pack's listing as an admin manages it.</summary>
public sealed record OfficialPackListingView(Guid PackId, string Slug, string Title, PackListingVisibility Visibility, PackListingStatus Status, string Publisher, string Version);
