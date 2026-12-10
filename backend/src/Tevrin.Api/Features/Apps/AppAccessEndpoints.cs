using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Platform.Access;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.Api.Features.Apps;

/// <summary>FR-486, FR-500: one of an app's grants: the workflow (pack), the scope to request and the grant's state
/// (<c>active</c>, <c>removed</c>, <c>blocked</c> or <c>revoked</c>).</summary>
public sealed record AppGrantDto(
    Guid PackId,
    string Slug,
    string Title,
    bool Official,
    string Scope,
    AppPackAccessState State,
    DateTimeOffset GrantedAt,
    DateTimeOffset ChangedAt);

/// <summary>FR-486: the workflow to request, by its slug (an official pack's slug is its pack id, e.g. <c>coach</c>).</summary>
public sealed record RequestAppAccessRequest(string? PackSlug);

/// <summary>
/// FR-523: one of a granted workflow's secrets that an app may provide (<c>either</c> or <c>consumer</c>), with its
/// description, the hosts the latest version sends it to, and the app's value's state (<c>not_set</c>, <c>set</c> or
/// <c>needs_confirming</c>), last 4 characters and confirmed hosts. Never the value.
/// </summary>
public sealed record AppPackSecretDto(
    string Name,
    string? Description,
    PackSecretProvider ProvidedBy,
    IReadOnlyList<string> Hosts,
    ConsumerSecretState State,
    string? Last4,
    IReadOnlyList<string> ConfirmedHosts,
    DateTimeOffset? UpdatedAt);

/// <summary>FR-523: give or replace the app's value (<c>value</c>, optional when one is stored) and confirm the hosts
/// listed now (<c>confirmHosts</c>: exactly the secret's <c>hosts</c>).</summary>
public sealed record SetAppPackSecretRequest(string? Value, IReadOnlyList<string>? ConfirmHosts);

/// <summary>
/// FR-486, FR-487, FR-523 (1.0.0, M102), §6 <c>/api/apps/{appId}/access[/{slug}[/secrets[/{name}]]]</c>: an app's access to
/// workflows and its own secret values. Only the app's owner (anyone else gets 404). The secrets need a browser session: a
/// PAT gets 403 <c>FORBIDDEN</c>. The work is <see cref="AppAccess"/> and <see cref="AppPackSecrets"/> (Tevrin.Platform);
/// the rules are <see cref="AppAccessRules"/> and <see cref="ConsumerSecretRules"/>.
/// </summary>
public static class AppAccessEndpoints
{
    public static IEndpointRouteBuilder MapAppAccessEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(DeveloperAppEndpoints.Route + "/{appId:guid}/access")
            .WithTags("Apps")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("", ListAppAccess)
            .WithName("ListAppAccess")
            .WithSummary("FR-486, FR-500: the app's grants in every state, most recently changed first (owner).");

        group.MapPost("", RequestAppAccess)
            .WithName("RequestAppAccess")
            .WithSummary("FR-486, §4.108: grant the app a workflow's scope at once (owner): 201 for a new grant, 200 when it is already active (a no-op). "
                + "404 NOT_FOUND when the app's owner may not see the listing; 403 ACCESS_BLOCKED when the publisher blocked the app; 409 PACK_NOT_LISTED when the listing is unlisted; 409 LIMIT_EXCEEDED (reason grants) past 50 active grants.")
            .Produces<AppGrantDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{slug}", RemoveAppAccess)
            .WithName("RemoveAppAccess")
            .WithSummary("FR-487: remove the app's grant (owner); the client loses the scope at once (its next token request for it gets invalid_scope) and the app may request it again. Its secret values are kept. Removing a removed grant is a no-op; 409 CONFLICT for a blocked or revoked one.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var secrets = group.MapGroup("/{slug}/secrets")
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        secrets.MapGet("", ListAppPackSecrets)
            .WithName("ListAppPackSecrets")
            .WithSummary("FR-523: the workflow's secrets the app may provide (either or consumer), with their description, the hosts the latest version sends each to and the app's value's state (not_set, set with its last 4 characters, needs_confirming). Never a value. Owner, browser session only.");

        secrets.MapPut("/{name}", SetAppPackSecret)
            .WithName("SetAppPackSecret")
            .WithSummary("FR-523: give or replace the app's value and confirm the hosts listed now (confirmHosts must equal the secret's hosts); with no value, confirm the hosts for the stored one. The value is stored encrypted and never returned. "
                + "400 VALIDATION for a publisher secret, a missing or bad value, or other hosts. Owner, browser session only.")
            .ProducesValidationProblem();

        secrets.MapDelete("/{name}", RemoveAppPackSecret)
            .WithName("RemoveAppPackSecret")
            .WithSummary("FR-523: remove the app's value (a no-op when none is stored). 400 VALIDATION for a publisher secret. Owner, browser session only.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem();

        return app;
    }

    private static async Task<Results<Ok<List<AppGrantDto>>, ProblemHttpResult>> ListAppAccess(
        Guid appId, ICurrentUser currentUser, AppAccess access, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        return app is null ? NotFound() : TypedResults.Ok((await access.ListForAppAsync(app.Id, cancellationToken)).Select(ToDto).ToList());
    }

    private static async Task<Results<Created<AppGrantDto>, Ok<AppGrantDto>, ValidationProblem, ProblemHttpResult>> RequestAppAccess(
        Guid appId, RequestAppAccessRequest request, ICurrentUser currentUser, AppAccess access, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        var granted = await access.RequestAsync(app, request.PackSlug, currentUser.Actor, cancellationToken);
        if (granted.IsFailure)
        {
            return granted.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(granted.Error) : ApiProblems.FromError(granted.Error);
        }

        var dto = ToDto(granted.Value.Grant);
        return granted.Value.Changed ? TypedResults.Created($"{DeveloperAppEndpoints.Route}/{appId}/access/{dto.Slug}", dto) : TypedResults.Ok(dto);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveAppAccess(
        Guid appId, string slug, ICurrentUser currentUser, AppAccess access, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        var removed = await access.RemoveAsync(app, slug, currentUser.Actor, cancellationToken);
        return removed.IsSuccess ? TypedResults.NoContent() : ApiProblems.FromError(removed.Error!);
    }

    private static async Task<Results<Ok<List<AppPackSecretDto>>, ProblemHttpResult>> ListAppPackSecrets(
        Guid appId, string slug, ICurrentUser currentUser, AppAccess access, AppPackSecrets secrets, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        var listed = await secrets.ListAsync(app, slug, cancellationToken);
        return listed.IsSuccess ? TypedResults.Ok(listed.Value.Select(ToDto).ToList()) : ApiProblems.FromError(listed.Error!);
    }

    private static async Task<Results<Ok<AppPackSecretDto>, ValidationProblem, ProblemHttpResult>> SetAppPackSecret(
        Guid appId, string slug, string name, SetAppPackSecretRequest request, ICurrentUser currentUser, AppAccess access, AppPackSecrets secrets, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        var set = await secrets.SetAsync(app, slug, name, request.Value, request.ConfirmHosts, currentUser.Actor, cancellationToken);
        return set.IsSuccess ? TypedResults.Ok(ToDto(set.Value))
            : set.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(set.Error)
            : ApiProblems.FromError(set.Error);
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RemoveAppPackSecret(
        Guid appId, string slug, string name, ICurrentUser currentUser, AppAccess access, AppPackSecrets secrets, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        var removed = await secrets.RemoveAsync(app, slug, name, currentUser.Actor, cancellationToken);
        return removed.IsSuccess ? TypedResults.NoContent()
            : removed.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(removed.Error)
            : ApiProblems.FromError(removed.Error);
    }

    private static ProblemHttpResult NotFound() => ApiProblems.NotFound("The app was not found.");

    private static AppGrantDto ToDto(AppGrantView g) => new(g.PackId, g.Slug, g.Title, g.Official, g.Scope, g.State, g.GrantedAt, g.ChangedAt);

    private static AppPackSecretDto ToDto(AppPackSecretView s) =>
        new(s.Name, s.Description, ToStored(s.ProvidedBy), s.Hosts, s.State, s.Last4, s.ConfirmedHosts, s.UpdatedAt);

    private static PackSecretProvider ToStored(UserPackSecretProvider provider) =>
        provider == UserPackSecretProvider.Consumer ? PackSecretProvider.Consumer
        : provider == UserPackSecretProvider.Either ? PackSecretProvider.Either
        : PackSecretProvider.Publisher;
}
