using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Access;

namespace Tevrin.Api.Features.Packs;

/// <summary>FR-488: an app's runs of the pack in the last 30 days, for one published (or withdrawn) version.</summary>
public sealed record PackAccessRunCountDto(string Version, int Runs);

/// <summary>
/// FR-488: an app with a grant for the pack, as the pack's Owners see it on the Publish page: the app's name, its owner's
/// display name (<c>null</c> once deleted), the grant's state and dates, and run counts for the last 30 days per version.
/// No client id, run id, input, subject or secret value.
/// </summary>
public sealed record PackAccessAppDto(
    Guid AppId,
    string AppName,
    string? OwnerName,
    AppPackAccessState State,
    DateTimeOffset GrantedAt,
    DateTimeOffset ChangedAt,
    IReadOnlyList<PackAccessRunCountDto> RunsLast30Days);

/// <summary>
/// FR-487, FR-488 (1.0.0, M102), §6 <c>…/pack/access</c>, <c>…/pack/access/{appId}/block|unblock</c>: the apps with access
/// to an engine project's pack. Only the pack's Owners (an admin counts as Owner). The work is <see cref="AppAccess"/>.
/// </summary>
public static class PackAccessEndpoints
{
    internal static void MapAccess(RouteGroupBuilder group)
    {
        UserPackEndpoints.Describe<IReadOnlyList<PackAccessAppDto>>(
            group.MapGet("/access", async (Guid id, IProjectAccess access, AppAccess apps, CancellationToken ct) =>
                await UserPackEndpoints.Run(access, id, ProjectAction.ChangeSettings, async () => Map(await apps.ListForPackAsync(id, ct)), ct)),
            "ListPackAccess",
            "FR-488: the apps with a grant for the pack in any state (Owner), most recently changed first: app name, owner display name, granted date, state, and run counts for the last 30 days per version. No run content, inputs, subjects or secret values.");

        UserPackEndpoints.Describe<PackAccessAppDto>(
            group.MapPost("/access/{appId:guid}/block", (Guid id, Guid appId, IProjectAccess access, ICurrentUser user, AppAccess apps, CancellationToken ct) =>
                SetBlockedAsync(id, appId, block: true, access, user, apps, ct)),
            "BlockPackAccess",
            "FR-487, §4.109: block an app (Owner or admin): an active grant ends at once (its token requests for the scope get invalid_scope, the consumer API ACCESS_REVOKED) and its requests get 403 ACCESS_BLOCKED. Blocking a blocked app is a no-op. 404 NOT_FOUND when the app has no grant for the pack; 409 CONFLICT for a revoked grant.");

        UserPackEndpoints.Describe<PackAccessAppDto>(
            group.MapPost("/access/{appId:guid}/unblock", (Guid id, Guid appId, IProjectAccess access, ICurrentUser user, AppAccess apps, CancellationToken ct) =>
                SetBlockedAsync(id, appId, block: false, access, user, apps, ct)),
            "UnblockPackAccess",
            "FR-487, §4.109: unblock an app (Owner or admin): its grant becomes removed, so the app must request access again. 404 NOT_FOUND when the app has no grant for the pack; 409 CONFLICT when it isn't blocked.");
    }

    private static async Task<Results<Ok<PackAccessAppDto>, ValidationProblem, ProblemHttpResult>> SetBlockedAsync(
        Guid id, Guid appId, bool block, IProjectAccess access, ICurrentUser user, AppAccess apps, CancellationToken cancellationToken) =>
        await UserPackEndpoints.Run(
            access,
            id,
            ProjectAction.ChangeSettings,
            async () =>
            {
                var changed = await apps.SetBlockedAsync(id, appId, block, user.Actor, cancellationToken);
                return changed.IsSuccess ? Result.Success(ToDto(changed.Value)) : Result.Failure<PackAccessAppDto>(changed.Error!);
            },
            cancellationToken);

    private static Result<IReadOnlyList<PackAccessAppDto>> Map(Result<IReadOnlyList<PackAccessAppView>> result) =>
        result.IsSuccess
            ? Result.Success<IReadOnlyList<PackAccessAppDto>>([.. result.Value.Select(ToDto)])
            : Result.Failure<IReadOnlyList<PackAccessAppDto>>(result.Error!);

    private static PackAccessAppDto ToDto(PackAccessAppView v) =>
        new(v.AppId, v.AppName, v.OwnerName, v.State, v.GrantedAt, v.ChangedAt, [.. v.RunsLast30Days.Select(r => new PackAccessRunCountDto(r.Version, r.Runs))]);
}
