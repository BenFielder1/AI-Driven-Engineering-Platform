using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Access;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Admin;

/// <summary>
/// FR-484 (1.0.0, M101), §2 "unlist an official pack" (Admin): the official packs' listings on this instance. The start-up
/// sync creates them public and listed; an admin unlists one here (for example <c>markets</c> with no Alpaca keys) and may
/// list it again. A user pack's listing is its Owner's (<c>…/pack/listing</c>), where an admin counts as Owner.
/// </summary>
public static class AdminPackEndpoints
{
    public static IEndpointRouteBuilder MapAdminPackEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin/official-packs")
            .WithTags("Admin")
            .RequireAuthorization(AuthConstants.AdminPolicy)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("", async (PackListings listings, CancellationToken ct) =>
                TypedResults.Ok<IReadOnlyList<OfficialPackListingDto>>([.. (await listings.ListOfficialAsync(ct)).Select(l => l.ToDto())]))
            .WithName("ListOfficialPackListings")
            .WithSummary("FR-484: the official packs' listings on this instance (visibility, status), published by Tevrin at the product version. Admins only.")
            .Produces<IReadOnlyList<OfficialPackListingDto>>();

        group.MapPost("/{slug}/unlist", (string slug, ICurrentUser user, PackListings listings, CancellationToken ct) => SetAsync(slug, false, user, listings, ct))
            .WithName("UnlistOfficialPack")
            .WithSummary("FR-484: unlist an official pack on this instance (hidden from browsing and new access requests; existing access keeps working). Repeating it is a no-op. 404 NOT_FOUND for a slug that isn't an official pack. Admins only.")
            .Produces<OfficialPackListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{slug}/list", (string slug, ICurrentUser user, PackListings listings, CancellationToken ct) => SetAsync(slug, true, user, listings, ct))
            .WithName("ListOfficialPack")
            .WithSummary("FR-484: list an unlisted official pack again. Repeating it is a no-op. 404 NOT_FOUND for a slug that isn't an official pack. Admins only.")
            .Produces<OfficialPackListingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    private static async Task<Results<Ok<OfficialPackListingDto>, ProblemHttpResult>> SetAsync(
        string slug, bool listed, ICurrentUser user, PackListings listings, CancellationToken cancellationToken)
    {
        var result = await listings.SetOfficialListedAsync(slug, listed, PackPublishingEndpoints.Actor(user), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value.ToDto()) : ApiProblems.FromError(result.Error!);
    }
}
