using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-485: a listing in the marketplace. <c>publisher</c> is "Tevrin" for an official pack, else the display name of who
/// published the latest version (<c>null</c> once that account is deleted). <c>seenAs</c> is why the caller may see it
/// (§4.108): <c>public</c>, <c>member</c> (of the pack's engine project), <c>invited</c> (their verified email) or
/// <c>admin</c>.
/// </summary>
public sealed record MarketplaceListingDto(
    Guid PackId,
    string Slug,
    string Title,
    string Summary,
    IReadOnlyList<string> Tags,
    bool Official,
    PackListingVisibility Visibility,
    string? Publisher,
    string? LatestVersion,
    ListingSight SeenAs);

/// <summary>FR-479, FR-485: a published (or withdrawn) version on the listing page, with its release notes (Markdown).</summary>
public sealed record MarketplaceVersionDto(string Version, PackVersionState State, string? Notes, DateTimeOffset? PublishedAt);

/// <summary>
/// FR-480, FR-485: a listing's page: the listing, its Markdown description and status (<c>listed</c>, or <c>unlisted</c>
/// when reached by direct link), what the latest version shows (<c>detail</c>: the scope, pipelines with their inputs'
/// schemas and gates, the hosts it calls and its secrets; <c>null</c> when it doesn't load) and its versions, highest
/// first.
/// </summary>
public sealed record MarketplaceListingDetailDto(
    MarketplaceListingDto Listing,
    string Description,
    PackListingStatus Status,
    PackListingDetailDto? Detail,
    IReadOnlyList<MarketplaceVersionDto> Versions);

/// <summary>
/// FR-485 (1.0.0, M101), §6 <c>/api/marketplace</c>: browsing packs and a pack's listing page, for any signed-in user. Who
/// may see a listing is §4.108 (<see cref="ListingVisibilityRules"/>); a listing the caller may not see is 404. The work is
/// <see cref="Marketplace"/> (Tevrin.Platform).
/// </summary>
public static class MarketplaceEndpoints
{
    public static IEndpointRouteBuilder MapMarketplaceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/marketplace")
            .WithTags("Marketplace")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("", BrowseAsync)
            .WithName("BrowseMarketplace")
            .WithSummary("FR-485: the listed packs the caller may see (§4.108), in title order. search matches the title, summary and tags (case-insensitive); filter is official, public (public user packs) or private_invited (private packs the caller may see); tag matches one tag exactly. Paged (page from 1, limit up to 100). Rate limited per user.")
            .RequireRateLimiting(AuthConstants.MarketplaceSearchRateLimit)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/{slug}", GetAsync)
            .WithName("GetMarketplaceListing")
            .WithSummary("FR-480, FR-485: a pack's listing page: the listing, its description, what the latest version shows (pipelines with their inputs' schemas and gates, the scope, the hosts it calls, its secrets) and the versions with notes. An unlisted pack is shown by direct link. 404 NOT_FOUND when the caller may not see it (§4.108), or it is withdrawn.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Results<Ok<PagedResult<MarketplaceListingDto>>, ProblemHttpResult>> BrowseAsync(
        ICurrentUser currentUser,
        SystemRoleLookup roles,
        Marketplace marketplace,
        CancellationToken cancellationToken,
        [Range(1, int.MaxValue)] int page = 1,
        [Range(1, MarketplaceSearch.MaxPageLimit)] int limit = 20,
        [MaxLength(MarketplaceSearch.SearchMaxLength)] string? search = null,
        [WireEnum(typeof(MarketplaceFilter))] string? filter = null,
        [MaxLength(PackListingRules.TagMaxLength)] string? tag = null)
    {
        if (await ViewerAsync(currentUser, roles, cancellationToken) is not { } viewer)
        {
            return ApiProblems.Of(ErrorCodes.Unauthenticated, "Sign in to continue.");
        }

        var query = new MarketplaceQuery(search, filter is null ? null : EnumStrings.Parse<MarketplaceFilter>(filter), tag, page, limit);
        var result = await marketplace.BrowseAsync(viewer, query, cancellationToken);
        return TypedResults.Ok(new PagedResult<MarketplaceListingDto>([.. result.Items.Select(ToDto)], result.Page, result.Limit, result.Total));
    }

    private static async Task<Results<Ok<MarketplaceListingDetailDto>, ProblemHttpResult>> GetAsync(
        string slug, ICurrentUser currentUser, SystemRoleLookup roles, Marketplace marketplace, CancellationToken cancellationToken)
    {
        if (await ViewerAsync(currentUser, roles, cancellationToken) is not { } viewer)
        {
            return ApiProblems.Of(ErrorCodes.Unauthenticated, "Sign in to continue.");
        }

        var result = await marketplace.GetAsync(viewer, slug, cancellationToken);
        if (result.IsFailure)
        {
            return ApiProblems.FromError(result.Error!);
        }

        var d = result.Value;
        return TypedResults.Ok(new MarketplaceListingDetailDto(
            ToDto(d.Item),
            d.Description,
            d.Status,
            d.Detail?.ToDto(),
            [.. d.Versions.Select(v => new MarketplaceVersionDto(v.Version, v.State, v.Notes, v.PublishedAt))]));
    }

    private static async Task<MarketplaceViewer?> ViewerAsync(ICurrentUser currentUser, SystemRoleLookup roles, CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId
            ? new MarketplaceViewer(userId, await roles.GetAsync(userId, cancellationToken) == SystemRole.Admin)
            : null;

    private static MarketplaceListingDto ToDto(MarketplaceItem i) =>
        new(i.PackId, i.Slug, i.Title, i.Summary, i.Tags, i.Official, i.Visibility, i.Publisher, i.LatestVersion, i.SeenAs);
}
