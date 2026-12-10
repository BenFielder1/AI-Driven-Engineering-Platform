using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>FR-482: an invited address, as the pack's Owners see it: when it was added and by whom (display name;
/// <c>null</c> once that account is deleted).</summary>
public sealed record PackInviteDto(string Email, DateTimeOffset AddedAt, Guid? AddedBy, string? AddedByName);

/// <summary>FR-482: addresses to invite (1–200 per request); those already invited are skipped.</summary>
public sealed record AddPackInvitesRequest(IReadOnlyList<string?>? Emails);

/// <summary>
/// FR-482 (1.0.0, M101), §6 <c>…/pack/invites[/{email}]</c>: a pack's private invite list. Only the pack's Owners (an
/// admin counts as Owner) see or change it. The work is <see cref="PackInvites"/> (Tevrin.Platform).
/// </summary>
public static class PackInviteEndpoints
{
    internal static void MapInvites(RouteGroupBuilder group)
    {
        UserPackEndpoints.Describe<IReadOnlyList<PackInviteDto>>(
            group.MapGet("/invites", async (Guid id, IProjectAccess access, PackInvites invites, CancellationToken ct) =>
                await UserPackEndpoints.Run(access, id, ProjectAction.ChangeSettings, async () => Map(await invites.ListAsync(id, ct)), ct)),
            "ListPackInvites",
            "FR-482: the pack's invited email addresses, oldest first (Owner). Only verified account emails match one (§4.108).");

        var add = group.MapPost("/invites", async (Guid id, AddPackInvitesRequest request, IProjectAccess access, ICurrentUser user, PackInvites invites, CancellationToken ct) =>
                await UserPackEndpoints.Run(
                    access, id, ProjectAction.ChangeSettings, async () => Map(await invites.AddAsync(id, request.Emails, PackPublishingEndpoints.Actor(user), ct)), ct))
            .RequireRateLimiting(AuthConstants.PackInviteRateLimit);
        UserPackEndpoints.Describe<IReadOnlyList<PackInviteDto>>(
            add,
            "AddPackInvites",
            "FR-482: invite email addresses (Owner); those already invited are skipped, and the whole list is returned. Takes effect at once. When SMTP is configured and the pack is published, a new address gets one notice with the listing link, once per pack ever (sent in the background; a failed send never fails this request). 400 VALIDATION listing every bad address; 409 LIMIT_EXCEEDED past 200 addresses; 429 RATE_LIMITED past the per-user rate.");
        add.ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapDelete("/invites/{email}", RemoveAsync)
            .WithName("RemovePackInvite")
            .WithSummary("FR-482: remove an invited address (Owner), compared case-insensitively. Takes effect at once: that account's apps lose access to the pack (ACCESS_REVOKED). 404 NOT_FOUND when it isn't invited.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveAsync(
        Guid id, string email, IProjectAccess access, ICurrentUser user, PackInvites invites, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.ChangeSettings, cancellationToken);
        var removed = grant.IsFailure ? Result.Failure(grant.Error!) : await invites.RemoveAsync(id, email, PackPublishingEndpoints.Actor(user), cancellationToken);
        return removed.IsSuccess ? TypedResults.NoContent() : ApiProblems.FromError(removed.Error!);
    }

    private static Result<IReadOnlyList<PackInviteDto>> Map(Result<IReadOnlyList<PackInviteView>> result) =>
        result.IsSuccess
            ? Result.Success<IReadOnlyList<PackInviteDto>>([.. result.Value.Select(i => new PackInviteDto(i.Email, i.AddedAt, i.AddedBy, i.AddedByName))])
            : Result.Failure<IReadOnlyList<PackInviteDto>>(result.Error!);
}
