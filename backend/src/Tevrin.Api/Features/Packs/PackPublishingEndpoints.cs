using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-479–FR-481 (1.0.0, M101), §6: publishing an engine project's user pack. Viewers list versions and read the listing;
/// the Owner (or an admin, who counts as Owner) publishes, withdraws, restores and edits the listing. The work is
/// <see cref="PackPublisher"/> and <see cref="PackListings"/> (Tevrin.Platform); the rules are in Tevrin.Platform.Domain.
/// </summary>
public static class PackPublishingEndpoints
{
    internal static void MapPublishing(RouteGroupBuilder group)
    {
        UserPackEndpoints.Describe<IReadOnlyList<PackVersionDto>>(
            group.MapGet("/versions", async (Guid id, IProjectAccess access, PackPublisher publisher, CancellationToken ct) =>
                await UserPackEndpoints.Run(access, id, ProjectAction.View, async () => Map(await publisher.ListVersionsAsync(id, ct), l => (IReadOnlyList<PackVersionDto>)[.. l.Select(v => v.ToDto())]), ct)),
            "ListPackVersions",
            "FR-479: the pack's published and withdrawn versions, highest first; drafts aren't listed (Viewer+).");

        group.MapPost("/versions", PublishAsync)
            .WithName("PublishPackVersion")
            .WithSummary("FR-479: publish the current draft as version x.y.z with release notes (Owner). The first publish sets the slug (never changed after) and creates the scope pack:<slug> and the listing (private, listed). "
                + "400 VERSION_INVALID (not x.y.z), VALIDATION (notes, slug format, slug missing on the first publish or changed later); 409 PACK_SLUG_TAKEN (reserved or in use), VERSION_NOT_GREATER, PACK_INVALID (a pipeline or rule has problems, no pipeline, or a used secret has no value and isn't consumer-provided), CONFLICT (nothing changed since the latest published version).")
            .Produces<PackVersionDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        UserPackEndpoints.Describe<PackVersionDto>(
            group.MapPost("/versions/{version}/withdraw", async (Guid id, string version, IProjectAccess access, ICurrentUser user, PackPublisher publisher, CancellationToken ct) =>
                await UserPackEndpoints.Run(access, id, ProjectAction.ChangeSettings, async () => Map(await publisher.WithdrawVersionAsync(id, version, Actor(user), ct), v => v.ToDto()), ct)),
            "WithdrawPackVersion",
            "FR-481: withdraw one published version (Owner or admin): new runs of it are refused with PACK_VERSION_UNAVAILABLE; active runs finish. 404 NOT_FOUND for a version never published; 409 CONFLICT when already withdrawn.");

        UserPackEndpoints.Describe<PackListingDto>(
            group.MapPost("/withdraw", async (Guid id, IProjectAccess access, ICurrentUser user, PackPublisher publisher, CancellationToken ct) =>
                await UserPackEndpoints.Run(access, id, ProjectAction.ChangeSettings, async () => Map(await publisher.WithdrawAsync(id, Actor(user), ct), l => l.ToDto()), ct)),
            "WithdrawPack",
            "FR-481: withdraw the pack (Owner or admin): the listing becomes withdrawn (hidden), new runs are refused with PACK_VERSION_UNAVAILABLE and every app's access stops; active runs finish. 409 CONFLICT before the first publish or when already withdrawn.");

        UserPackEndpoints.Describe<PackListingDto>(
            group.MapPost("/restore", async (Guid id, IProjectAccess access, ICurrentUser user, PackPublisher publisher, CancellationToken ct) =>
                await UserPackEndpoints.Run(access, id, ProjectAction.ChangeSettings, async () => Map(await publisher.RestoreAsync(id, Actor(user), ct), l => l.ToDto()), ct)),
            "RestorePack",
            "FR-481: undo a withdrawal (Owner): the listing becomes unlisted (list it again with PUT …/pack/listing); apps must request access again. 409 CONFLICT when the pack isn't withdrawn.");

        UserPackEndpoints.Describe<PackListingDto>(
            group.MapGet("/listing", async (Guid id, IProjectAccess access, PackListings listings, CancellationToken ct) =>
                await UserPackEndpoints.Run(access, id, ProjectAction.View, async () => Map(await listings.GetAsync(id, ct), l => l.ToDto()), ct)),
            "GetPackListing",
            "FR-480: the pack's listing and what the latest published version shows: pipelines, inputs' schemas, gates, the scope, the hosts its tools and data sources call, and its secrets with who provides them (Viewer+).");

        UserPackEndpoints.Describe<PackListingDto>(
            group.MapPut("/listing", UpdateListingAsync),
            "UpdatePackListing",
            "FR-480: edit the listing (Owner): visibility, status (listed or unlisted), summary (≤ 160), description (≤ 10,000), up to 5 tags. 400 VALIDATION listing every problem; 409 CONFLICT when withdrawn or the version is stale.");
    }

    private static async Task<Results<Created<PackVersionDto>, ValidationProblem, ProblemHttpResult>> PublishAsync(
        Guid id, PublishPackVersionRequest request, IProjectAccess access, ICurrentUser user, PackPublisher publisher, CancellationToken cancellationToken)
    {
        var result = await UserPackEndpoints.Run(
            access,
            id,
            ProjectAction.ChangeSettings,
            async () => Map(await publisher.PublishAsync(id, new PackPublishRequest(request.Version, request.Notes, request.Slug), Actor(user), cancellationToken), v => v.ToDto()),
            cancellationToken);
        return result.Result switch
        {
            Ok<PackVersionDto> ok => TypedResults.Created($"{UserPackEndpoints.Route.Replace("{id:guid}", id.ToString(), StringComparison.Ordinal)}/versions/{ok.Value!.Version}", ok.Value),
            ValidationProblem invalid => invalid,
            _ => (ProblemHttpResult)result.Result,
        };
    }

    private static async Task<Results<Ok<PackListingDto>, ValidationProblem, ProblemHttpResult>> UpdateListingAsync(
        Guid id, UpdatePackListingRequest request, IProjectAccess access, ICurrentUser user, PackListings listings, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.ChangeSettings, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var missing = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request.Visibility is null)
        {
            missing["visibility"] = ["Choose public or private."];
        }

        if (request.Status is null)
        {
            missing["status"] = ["Choose listed or unlisted."];
        }

        if (missing.Count > 0)
        {
            return ApiProblems.Validation(missing, "The listing is invalid.");
        }

        var edit = new PackListingEdit(request.Visibility!.Value, request.Status!.Value, request.Summary, request.Description, request.Tags, request.Version);
        var updated = await listings.UpdateAsync(id, edit, Actor(user), cancellationToken);
        if (updated.IsSuccess)
        {
            return TypedResults.Ok(updated.Value.ToDto());
        }

        return updated.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(updated.Error) : ApiProblems.FromError(updated.Error);
    }

    internal static PackActor Actor(ICurrentUser user) => new(user.UserId, user.Actor);

    private static Result<TOut> Map<TIn, TOut>(Result<TIn> result, Func<TIn, TOut> map) =>
        result.IsSuccess ? Result.Success(map(result.Value)) : Result.Failure<TOut>(result.Error!);
}
