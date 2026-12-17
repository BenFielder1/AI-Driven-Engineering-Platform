using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Notifications;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-591 (1.1.0), §6 <c>/api/me/notification-rules</c>: the caller's notification table (§4.142's events by group, the
/// defaults and the caller's choices). Reading needs a signed-in user (a browser session or an API token); changing it a
/// browser session (§2). It replaces the mute list; the old
/// <c>/api/me/notification-preferences</c> route stays, mapped onto the same rules.
/// </summary>
public static class NotificationRuleEndpoints
{
    public static IEndpointRouteBuilder MapNotificationRuleEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me/notification-rules")
            .WithTags("Notifications")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("", GetNotificationRulesAsync)
            .WithName("GetMyNotificationRules")
            .WithSummary("FR-591: the caller's notification table: every event of §4.142 by group (waiting for you, runs, releases and deployments, connections and account, security), " +
                "with its default and the caller's choice (in app on or off; email off, now or digest), whether email can reach the caller, the digest hour and the personal channel limit.")
            .Produces<NotificationRulesDto>();

        group.MapPut("", UpdateNotificationRulesAsync)
            .WithName("UpdateMyNotificationRules")
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .WithSummary("FR-591: replace the caller's notification table. An event left out goes back to its default; only choices that differ from the default are stored. " +
                "Security events are always on (in app and by email); digest needs the in-app notice on. 400 VALIDATION for a repeated event, a changed Security event or in-app off with digest. Answers the new table. Browser session only (403 FORBIDDEN for an API token).")
            .Produces<NotificationRulesDto>()
            .ProducesValidationProblem();

        return app;
    }

    private static async Task<Results<Ok<NotificationRulesDto>, ProblemHttpResult>> GetNotificationRulesAsync(
        ICurrentUser currentUser, TevrinDbContext db, IEmailTransport email, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var stored = await NotificationRuleStore.LoadAsync(db, userId, cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(db, userId, stored, email, cancellationToken));
    }

    private static async Task<Results<Ok<NotificationRulesDto>, ValidationProblem, ProblemHttpResult>> UpdateNotificationRulesAsync(
        UpdateNotificationRulesRequest request,
        ICurrentUser currentUser,
        TevrinDbContext db,
        IEmailTransport email,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var checkedRules = UserNotificationRules.CheckUpdate([.. (request.Rules ?? []).Select(r => new RuleChoiceInput(r.Event, r.InApp, r.Email))]);
        if (checkedRules.IsFailure)
        {
            return ApiProblems.Validation(checkedRules.Error!);
        }

        var userId = currentUser.RequiredUserId;
        await NotificationRuleStore.ReplaceAsync(db, userId, checkedRules.Value, cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(db, userId, checkedRules.Value, email, cancellationToken));
    }

    /// <summary>The table of <paramref name="userId"/> with <paramref name="stored"/> rules.</summary>
    public static async Task<NotificationRulesDto> ToDtoAsync(
        TevrinDbContext db,
        Guid userId,
        IReadOnlyDictionary<NotificationRuleEvent, RuleChoice> stored,
        IEmailTransport email,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(email);
        var verified = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.EmailConfirmed).FirstOrDefaultAsync(cancellationToken);
        var groups = NotificationRuleCatalog.All
            .GroupBy(d => d.Group)
            .OrderBy(g => g.Key)
            .Select(g => new NotificationRuleGroupDto(g.Key, [.. g.Select(d =>
            {
                var choice = UserNotificationRules.Effective(d.Event, stored);
                return new NotificationRuleDto(d.Event, choice.InApp, choice.Email, d.Default.InApp, d.Default.Email, d.Locked, d.Actionable, d.RequiredRole);
            })]))
            .ToList();
        return new NotificationRulesDto(
            groups,
            UserNotificationRules.EmailStatus(email.IsConfigured, verified),
            NotificationDigestRules.SendHour,
            PersonalChannelRules.MaxChannels);
    }
}
