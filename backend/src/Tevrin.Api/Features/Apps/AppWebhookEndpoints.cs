using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Access;
using Tevrin.Platform.Apps;

namespace Tevrin.Api.Features.Apps;

/// <summary>FR-498: one of an app's webhooks: its URL, the §4.114 events it receives, whether it is paused, its failed
/// deliveries in a row, and when a rotated secret stops signing (<c>null</c> outside a rotation). Never a secret.</summary>
public sealed record AppWebhookDto(
    Guid Id, string Url, IReadOnlyList<string> Events, bool Paused, int FailureStreak, DateTimeOffset CreatedAt, DateTimeOffset? PreviousSecretExpiresAt);

/// <summary>FR-498: a webhook with its signing secret (<c>whsec_…</c>), shown only in this response (create and rotate).</summary>
public sealed record AppWebhookWithSecretDto(AppWebhookDto Webhook, string Secret);

/// <summary>FR-498: a new webhook: an <c>https://</c> URL (port 443, a public host, §4.107) and one or more of
/// <c>run.started</c>, <c>run.completed</c>, <c>run.failed</c>, <c>run.cancelled</c>, <c>run.vetoed</c>,
/// <c>gate.pending</c>, <c>gate.decided</c>, <c>input.required</c>.</summary>
public sealed record CreateAppWebhookRequest(string? Url, IReadOnlyList<string>? Events);

/// <summary>FR-498: change a webhook; fields left out are kept. <c>paused: false</c> resumes it and clears its streak.</summary>
public sealed record UpdateAppWebhookRequest(string? Url, IReadOnlyList<string>? Events, bool? Paused);

/// <summary>FR-498, §4.114: one delivery: the event (or <c>ping</c> for a test), its run and gate, where it stands, its
/// attempts, the next one's time, and the last HTTP status and error.</summary>
public sealed record AppWebhookDeliveryDto(
    Guid Id,
    string EventType,
    Guid? RunId,
    Guid? GateId,
    AppWebhookDeliveryStatus Status,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    int? LastStatusCode,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeliveredAt);

/// <summary>FR-498: a page of a webhook's deliveries, newest first.</summary>
public sealed record AppWebhookDeliveryListDto(IReadOnlyList<AppWebhookDeliveryDto> Items, string? NextCursor);

/// <summary>
/// FR-498 (1.0.0, M104), §6 <c>/api/apps/{appId}/webhooks[/{id}]</c>, <c>/rotate</c>, <c>/deliveries</c>: an app's
/// webhooks for its owner (anyone else gets 404). Creating and rotating return a secret, so they need a browser session
/// (a PAT gets 403 <c>FORBIDDEN</c>), as the app's client secret does. The work is <see cref="AppWebhooks"/>; deliveries
/// are sent by <see cref="AppWebhookDispatcher"/>.
/// </summary>
public static class AppWebhookEndpoints
{
    public static IEndpointRouteBuilder MapAppWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(DeveloperAppEndpoints.Route + "/{appId:guid}/webhooks")
            .WithTags("Apps")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("", ListAppWebhooks)
            .WithName("ListAppWebhooks")
            .WithSummary("FR-498: the app's webhooks, oldest first (owner). Never a secret.");

        group.MapGet("/{webhookId:guid}", GetAppWebhook)
            .WithName("GetAppWebhook")
            .WithSummary("FR-498: one of the app's webhooks (owner).");

        group.MapPatch("/{webhookId:guid}", UpdateAppWebhook)
            .WithName("UpdateAppWebhook")
            .WithSummary("FR-498: change the URL or events, or pause or resume (resuming clears the failure streak) (owner). 400 VALIDATION.")
            .ProducesValidationProblem();

        group.MapDelete("/{webhookId:guid}", DeleteAppWebhook)
            .WithName("DeleteAppWebhook")
            .WithSummary("FR-498: delete the webhook and its deliveries (owner).")
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/{webhookId:guid}/deliveries", ListAppWebhookDeliveries)
            .WithName("ListAppWebhookDeliveries")
            .WithSummary("FR-498, §4.114: the webhook's deliveries of the last 30 days, newest first, with their status (pending, delivered, failed), attempts and last HTTP status; cursor paging (limit 1–200, default 50) (owner).")
            .ProducesValidationProblem();

        group.MapPost("/{webhookId:guid}/test", TestAppWebhook)
            .WithName("TestAppWebhook")
            .WithSummary("FR-498, D-1.0.0-64: queue a signed ping delivery ({ id, type: \"ping\", createdAt, app }) to check the URL and signature; 202 with the delivery (owner). "
                + "429 RATE_LIMITED within a minute of the last ping (an older pending ping is superseded); 409 CONFLICT while the webhook is paused.")
            .Produces<AppWebhookDeliveryDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        var session = group.MapGroup("")
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        session.MapPost("", CreateAppWebhook)
            .WithName("CreateAppWebhook")
            .WithSummary("FR-498, §4.114: add a webhook with an https URL (port 443, a public host, §4.107) and its events; 201 with its signing secret, shown only now. "
                + "400 VALIDATION; 409 LIMIT_EXCEEDED (reason webhooks) past 5 per app. Owner, browser session only.")
            .Produces<AppWebhookWithSecretDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        session.MapPost("/{webhookId:guid}/rotate", RotateAppWebhookSecret)
            .WithName("RotateAppWebhookSecret")
            .WithSummary("FR-498: a new signing secret, shown only now; the previous one also signs (a second v1) for 24 hours. Owner, browser session only.");

        return app;
    }

    private static async Task<Results<Ok<List<AppWebhookDto>>, ProblemHttpResult>> ListAppWebhooks(
        Guid appId, ICurrentUser currentUser, AppAccess access, AppWebhooks webhooks, CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return AppNotFound();
        }

        return TypedResults.Ok((await webhooks.ListAsync(appId, cancellationToken)).Select(ToDto).ToList());
    }

    private static async Task<Results<Ok<AppWebhookDto>, ProblemHttpResult>> GetAppWebhook(
        Guid appId, Guid webhookId, ICurrentUser currentUser, AppAccess access, AppWebhooks webhooks, CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return AppNotFound();
        }

        return await webhooks.GetAsync(appId, webhookId, cancellationToken) is { } hook ? TypedResults.Ok(ToDto(hook)) : WebhookNotFound();
    }

    private static async Task<Results<Created<AppWebhookWithSecretDto>, ValidationProblem, ProblemHttpResult>> CreateAppWebhook(
        Guid appId, CreateAppWebhookRequest request, ICurrentUser currentUser, AppAccess access, AppWebhooks webhooks, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return AppNotFound();
        }

        var created = await webhooks.CreateAsync(app, request.Url, request.Events, currentUser.Actor, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(created.Error) : ApiProblems.FromError(created.Error);
        }

        var dto = new AppWebhookWithSecretDto(ToDto(created.Value.Webhook), created.Value.Secret);
        return TypedResults.Created($"{DeveloperAppEndpoints.Route}/{appId}/webhooks/{dto.Webhook.Id}", dto);
    }

    private static async Task<Results<Ok<AppWebhookDto>, ValidationProblem, ProblemHttpResult>> UpdateAppWebhook(
        Guid appId, Guid webhookId, UpdateAppWebhookRequest request, ICurrentUser currentUser, AppAccess access, AppWebhooks webhooks, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return AppNotFound();
        }

        var updated = await webhooks.UpdateAsync(app, webhookId, request.Url, request.Events, request.Paused, currentUser.Actor, cancellationToken);
        return updated.IsSuccess ? TypedResults.Ok(ToDto(updated.Value))
            : updated.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(updated.Error)
            : ApiProblems.FromError(updated.Error);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAppWebhook(
        Guid appId, Guid webhookId, ICurrentUser currentUser, AppAccess access, AppWebhooks webhooks, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return AppNotFound();
        }

        return await webhooks.DeleteAsync(app, webhookId, currentUser.Actor, cancellationToken) ? TypedResults.NoContent() : WebhookNotFound();
    }

    private static async Task<Results<Ok<AppWebhookWithSecretDto>, ProblemHttpResult>> RotateAppWebhookSecret(
        Guid appId, Guid webhookId, ICurrentUser currentUser, AppAccess access, AppWebhooks webhooks, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return AppNotFound();
        }

        var rotated = await webhooks.RotateAsync(app, webhookId, currentUser.Actor, cancellationToken);
        return rotated.IsSuccess
            ? TypedResults.Ok(new AppWebhookWithSecretDto(ToDto(rotated.Value.Webhook), rotated.Value.Secret))
            : ApiProblems.FromError(rotated.Error!);
    }

    private static async Task<Results<Ok<AppWebhookDeliveryListDto>, ValidationProblem, ProblemHttpResult>> ListAppWebhookDeliveries(
        Guid appId,
        Guid webhookId,
        [FromQuery] string? cursor,
        [FromQuery] int? limit,
        ICurrentUser currentUser,
        AppAccess access,
        AppWebhooks webhooks,
        CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return AppNotFound();
        }

        var size = limit ?? AppWebhooks.DefaultPageSize;
        if (size is < 1 or > AppWebhooks.MaxPageSize)
        {
            return Invalid("limit", $"limit must be between 1 and {AppWebhooks.MaxPageSize}.");
        }

        Guid? after = null;
        if (cursor is not null)
        {
            if (!Guid.TryParse(cursor, out var id))
            {
                return Invalid("cursor", "cursor must be a nextCursor value from a previous page.");
            }

            after = id;
        }

        return await webhooks.DeliveriesAsync(appId, webhookId, after, size, cancellationToken) is { } page
            ? TypedResults.Ok(new AppWebhookDeliveryListDto([.. page.Items.Select(ToDto)], page.NextCursor))
            : WebhookNotFound();
    }

    private static async Task<Results<Accepted<AppWebhookDeliveryDto>, ProblemHttpResult>> TestAppWebhook(
        Guid appId, Guid webhookId, ICurrentUser currentUser, AppAccess access, AppWebhooks webhooks, CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return AppNotFound();
        }

        var queued = await webhooks.TestAsync(appId, webhookId, cancellationToken);
        return queued.IsSuccess
            ? TypedResults.Accepted($"{DeveloperAppEndpoints.Route}/{appId}/webhooks/{webhookId}/deliveries", ToDto(queued.Value))
            : ApiProblems.FromError(queued.Error!);
    }

    private static ValidationProblem Invalid(string field, string message) =>
        ApiProblems.Validation(new DomainError(ErrorCodes.Validation, message) { Field = field });

    private static ProblemHttpResult AppNotFound() => ApiProblems.NotFound("The app was not found.");

    private static ProblemHttpResult WebhookNotFound() => ApiProblems.NotFound("The webhook was not found.");

    private static AppWebhookDto ToDto(AppWebhookView h) => new(h.Id, h.Url, h.Events, h.Paused, h.FailureStreak, h.CreatedAt, h.PreviousSecretExpiresAt);

    private static AppWebhookDeliveryDto ToDto(AppWebhookDelivery d) =>
        new(d.Id, d.EventType, d.RunId, d.GateId, d.Status, d.Attempts, d.NextAttemptAt, d.LastStatusCode, d.LastError, d.CreatedAt, d.DeliveredAt);
}
