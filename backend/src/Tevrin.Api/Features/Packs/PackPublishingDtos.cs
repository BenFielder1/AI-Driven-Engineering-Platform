using System.Text.Json;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

// FR-479–FR-481, FR-484 (1.0.0, M101): publishing a user pack, its listing and the official packs' listings.

/// <summary>FR-479: publish the current draft as <c>version</c> (<c>x.y.z</c>, greater than every published version) with
/// optional release notes (Markdown, at most 10,000 characters). <c>slug</c> is required on the first publish (§4.103) and
/// may be omitted or repeated after it; a different one is 400 <c>VALIDATION</c>.</summary>
public sealed record PublishPackVersionRequest(string? Version, string? Notes, string? Slug);

/// <summary>FR-479: a published or withdrawn version (immutable except its state). <c>publishedByName</c> is the
/// publisher's display name (<c>null</c> once the account is deleted).</summary>
public sealed record PackVersionDto(
    Guid Id,
    string Version,
    PackVersionState State,
    string ContentHash,
    string? Notes,
    Guid? PublishedBy,
    string? PublishedByName,
    DateTimeOffset? PublishedAt);

/// <summary>FR-480: an input of a published pipeline; <c>schema</c> is its JSON Schema for a <c>json</c> input.</summary>
public sealed record PackListingInputDto(string Key, string Title, ArtifactFormat Format, JsonElement? Schema);

/// <summary>FR-480: a gate of a published pipeline, on stage <c>stage</c>.</summary>
public sealed record PackListingGateDto(string Stage, string StageTitle, string Type, string? Description);

/// <summary>FR-480: a published pipeline; <c>id</c> is its marketplace id, <c>&lt;slug&gt;.&lt;key&gt;</c>.</summary>
public sealed record PackListingPipelineDto(string Id, string Key, string Title, IReadOnlyList<PackListingInputDto> Inputs, IReadOnlyList<PackListingGateDto> Gates);

/// <summary>FR-480, FR-522: a secret of the published version: who provides it and the hosts it is sent to (never a value).</summary>
public sealed record PackListingSecretDto(string Name, string? Description, PackSecretProvider ProvidedBy, IReadOnlyList<string> Hosts);

/// <summary>FR-480: what the listing shows from the latest published version, never written by the publisher: the scope,
/// the pipelines with their inputs' schemas and gates, the hosts its tools and data sources call (<c>sendsDataTo</c> is
/// the disclosure line, e.g. "Sends data to: api.acme.test"; <c>null</c> when it calls none) and its secrets.</summary>
public sealed record PackListingDetailDto(
    string Scope,
    IReadOnlyList<PackListingPipelineDto> Pipelines,
    IReadOnlyList<string> Hosts,
    string? SendsDataTo,
    IReadOnlyList<PackListingSecretDto> Secrets);

/// <summary>
/// FR-480, FR-481: a pack's listing. <c>exists</c> is false before the first publish or edit (the fields are the defaults
/// a first publish stores: private, listed). <c>latestVersion</c> and <c>detail</c> come from the latest published version
/// that isn't withdrawn (<c>null</c> when there is none). <c>version</c> is the listing's concurrency token.
/// </summary>
public sealed record PackListingDto(
    Guid PackId,
    string? Slug,
    bool Exists,
    PackListingVisibility Visibility,
    PackListingStatus Status,
    string Summary,
    string Description,
    IReadOnlyList<string> Tags,
    DateTimeOffset? UpdatedAt,
    uint Version,
    string? LatestVersion,
    PackListingDetailDto? Detail);

/// <summary>FR-480: an Owner's listing edit. <c>visibility</c> and <c>status</c> (<c>listed</c> or <c>unlisted</c>;
/// <c>withdrawn</c> is reached by withdrawing the pack) are required; <c>summary</c> at most 160 characters, one line;
/// <c>description</c> Markdown, at most 10,000; at most 5 <c>tags</c> (1–30 lower-case letters, digits and hyphens).
/// <c>version</c>, when sent, must be current (409 <c>CONFLICT</c>).</summary>
public sealed record UpdatePackListingRequest(
    PackListingVisibility? Visibility,
    PackListingStatus? Status,
    string? Summary,
    string? Description,
    IReadOnlyList<string?>? Tags,
    uint? Version);

/// <summary>FR-484: an official pack's listing on this instance, published by Tevrin at the product version.</summary>
public sealed record OfficialPackListingDto(Guid PackId, string Slug, string Title, PackListingVisibility Visibility, PackListingStatus Status, string Publisher, string Version);

internal static class PackPublishingMapping
{
    public static PackVersionDto ToDto(this PublishedPackVersion v) =>
        new(v.Id, v.Version, v.State, v.ContentHash, v.Notes, v.PublishedBy, v.PublishedByName, v.PublishedAt);

    public static OfficialPackListingDto ToDto(this OfficialPackListingView v) =>
        new(v.PackId, v.Slug, v.Title, v.Visibility, v.Status, v.Publisher, v.Version);

    public static PackListingDto ToDto(this PackListingView v) =>
        new(v.PackId, v.Slug, v.Exists, v.Visibility, v.Status, v.Summary, v.Description, v.Tags, v.UpdatedAt, v.RowVersion, v.LatestVersion, v.Detail is { } d ? ToDto(d) : null);

    internal static PackListingDetailDto ToDto(this ListingDetail d) => new(
        d.Scope,
        [.. d.Pipelines.Select(p => new PackListingPipelineDto(
            p.Id,
            p.Key,
            p.Title,
            [.. p.Inputs.Select(i => new PackListingInputDto(i.Key, i.Title, i.Format, JsonOf(i.Schema)))],
            [.. p.Gates.Select(g => new PackListingGateDto(g.Stage, g.StageTitle, g.Type, g.Description))]))],
        d.Hosts,
        d.SendsDataTo,
        [.. d.Secrets.Select(s => new PackListingSecretDto(s.Name, s.Description, ToStored(s.ProvidedBy), s.Hosts))]);

    private static PackSecretProvider ToStored(UserPackSecretProvider provider) => provider switch
    {
        UserPackSecretProvider.Either => PackSecretProvider.Either,
        UserPackSecretProvider.Consumer => PackSecretProvider.Consumer,
        _ => PackSecretProvider.Publisher,
    };

    private static JsonElement? JsonOf(string? text)
    {
        if (text is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
