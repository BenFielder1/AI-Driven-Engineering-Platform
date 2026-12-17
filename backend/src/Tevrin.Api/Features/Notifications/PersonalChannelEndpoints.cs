using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Notifications;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Notifications;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-592 (1.1.0), §6 <c>/api/me/notification-channels</c>: the caller's personal channels (at most 5), each receiving
/// the events it picked from every project the caller belongs to. Addresses follow the project channel checks and the
/// secrets their storage (Data Protection; never returned). Sends are SSRF-guarded at send time like project channels.
/// Browser session only. Another user's channel is 404. Every change writes <c>NOTIFICATION_CHANNEL_CHANGED</c>.
/// </summary>
public static partial class PersonalChannelEndpoints
{
    public static IEndpointRouteBuilder MapPersonalChannelEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/me/notification-channels")
            .WithTags("Notifications")
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("", ListChannelsAsync)
            .WithName("ListMyNotificationChannels")
            .WithSummary("FR-592: the caller's personal channels, oldest first, and the limit (5). Secrets are never returned. Browser session only.")
            .Produces<PersonalNotificationChannelsDto>();

        group.MapPost("", CreateChannelAsync)
            .WithName("CreateMyNotificationChannel")
            .WithSummary("FR-592: add a personal channel (email, slack, teams or webhook) with the events it receives. Addresses are checked as a project channel's: " +
                "an email address, or https URLs; a webhook needs a signing secret, and a Slack or Teams incoming-webhook URL is sent as secret and stored encrypted. " +
                "400 VALIDATION; 409 LIMIT_EXCEEDED for a sixth channel. Browser session only.")
            .Produces<PersonalNotificationChannelDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPatch("/{id:guid}", UpdateChannelAsync)
            .WithName("UpdateMyNotificationChannel")
            .WithSummary("FR-592: change a personal channel's address, secret or events; the type stays and omitted fields are kept. 400 VALIDATION; 404 NOT_FOUND. Browser session only.")
            .Produces<PersonalNotificationChannelDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:guid}", DeleteChannelAsync)
            .WithName("DeleteMyNotificationChannel")
            .WithSummary("FR-592: remove a personal channel; deliveries still waiting for it are skipped. 404 NOT_FOUND. Browser session only.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/test", TestChannelAsync)
            .WithName("TestMyNotificationChannel")
            .WithSummary("FR-592: send one test message to a personal channel now. The answer says whether it was sent, and why not. " +
                "At most 5 a minute per user (429 RATE_LIMITED). 404 NOT_FOUND. Browser session only.")
            .RequireRateLimiting(AuthConstants.NotificationChannelTestRateLimit)
            .Produces<PersonalNotificationChannelTestDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    private static async Task<Ok<PersonalNotificationChannelsDto>> ListChannelsAsync(
        ICurrentUser currentUser, TevrinDbContext db, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var channels = await db.UserNotificationChannels.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new PersonalNotificationChannelsDto([.. channels.Select(ToDto)], PersonalChannelRules.MaxChannels));
    }

    private static async Task<Results<Created<PersonalNotificationChannelDto>, ValidationProblem, ProblemHttpResult>> CreateChannelAsync(
        CreatePersonalNotificationChannelRequest request,
        ICurrentUser currentUser,
        TevrinDbContext db,
        ISecretProtector secrets,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var candidate = new ChannelCandidate(request.Type, request.Target, request.Secret);
        var checkedEvents = PersonalChannelRules.CheckEvents(request.Events);
        if (Combine(PersonalChannelRules.ValidateAddress(candidate), checkedEvents) is { } invalid)
        {
            return ApiProblems.Validation(invalid);
        }

        var userId = currentUser.RequiredUserId;
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await NotificationRuleStore.LockUserAsync(db, userId, cancellationToken);
        var count = await db.UserNotificationChannels.CountAsync(c => c.UserId == userId, cancellationToken);
        var allowed = PersonalChannelRules.CanAdd(count);
        if (allowed.IsFailure)
        {
            return ApiProblems.FromError(allowed.Error!);
        }

        var plan = ProjectSettingsRules.PlanChannel(candidate);
        var channel = new UserNotificationChannel
        {
            UserId = userId,
            Type = request.Type,
            Target = plan.StoredTarget,
            SecretEncrypted = plan.Secret == ChannelSecretChange.Set ? secrets.Protect(plan.NewSecret!) : null,
            Events = [.. checkedEvents.Value],
            CreatedAt = now,
        };
        db.UserNotificationChannels.Add(channel);
        AddChangeEvent(db, channel, "created", currentUser, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Created($"/api/me/notification-channels/{channel.Id}", ToDto(channel));
    }

    private static async Task<Results<Ok<PersonalNotificationChannelDto>, ValidationProblem, ProblemHttpResult>> UpdateChannelAsync(
        Guid id,
        UpdatePersonalNotificationChannelRequest request,
        ICurrentUser currentUser,
        TevrinDbContext db,
        ISecretProtector secrets,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequiredUserId;
        var channel = await db.UserNotificationChannels.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);
        if (channel is null)
        {
            return ApiProblems.NotFound("The channel was not found.");
        }

        var saved = new SavedChannel(channel.Type, channel.Target, channel.SecretEncrypted is not null);
        var candidate = new ChannelCandidate(channel.Type, request.Target ?? channel.Target, request.Secret, request.ClearSecret, saved);
        var checkedEvents = PersonalChannelRules.CheckEvents(request.Events ?? PersonalChannelRules.Events(channel.Events));
        if (Combine(PersonalChannelRules.ValidateAddress(candidate), checkedEvents) is { } invalid)
        {
            return ApiProblems.Validation(invalid);
        }

        var plan = ProjectSettingsRules.PlanChannel(candidate);
        channel.Target = plan.StoredTarget;
        channel.SecretEncrypted = plan.Secret switch
        {
            ChannelSecretChange.Set => secrets.Protect(plan.NewSecret!),
            ChannelSecretChange.Keep => channel.SecretEncrypted,
            _ => null,
        };
        channel.Events = [.. checkedEvents.Value];
        var now = time.GetUtcNow();
        AddChangeEvent(db, channel, "updated", currentUser, now);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToDto(channel));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteChannelAsync(
        Guid id, ICurrentUser currentUser, TevrinDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var channel = await db.UserNotificationChannels.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);
        if (channel is null)
        {
            return ApiProblems.NotFound("The channel was not found.");
        }

        db.UserNotificationChannels.Remove(channel);
        AddChangeEvent(db, channel, "deleted", currentUser, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<PersonalNotificationChannelTestDto>, ProblemHttpResult>> TestChannelAsync(
        Guid id,
        ICurrentUser currentUser,
        TevrinDbContext db,
        IEnumerable<INotificationChannelSender> senders,
        IOptions<AppOptions> app,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var channel = await db.UserNotificationChannels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);
        if (channel is null)
        {
            return ApiProblems.NotFound("The channel was not found.");
        }

        var sender = senders.FirstOrDefault(s => s.Type == channel.Type);
        if (sender is null)
        {
            return TypedResults.Ok(new PersonalNotificationChannelTestDto(false, "No sender for this channel type."));
        }

        var now = time.GetUtcNow();
        var message = new ChannelMessage(
            Guid.CreateVersion7(),
            $"test:{channel.Id:D}",
            "test",
            null,
            string.Empty,
            "Test message from Tevrin",
            "Your personal channel works. It will receive the events you picked in Settings → Notifications.",
            app.Value.Absolute("/settings/notifications"),
            null,
            null,
            now);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(DeliveryPolicy.MaxSendTimeout);
        ChannelSendResult result;
        try
        {
            result = await sender.SendAsync(channel.ToConfig(), message, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            result = new ChannelSendResult(DeliveryAttemptResult.TransientFailure, "The send timed out.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // As the dispatcher records a failed attempt: the exception's type only, never its message (it may hold a URL).
            result = new ChannelSendResult(DeliveryAttemptResult.TransientFailure, $"Unexpected {ex.GetType().Name}.");
        }

        var logger = loggers.CreateLogger(typeof(PersonalChannelEndpoints));
        LogTested(logger, channel.Id, channel.Type, result.Result);
        return TypedResults.Ok(new PersonalNotificationChannelTestDto(result.Result == DeliveryAttemptResult.Sent, result.Result == DeliveryAttemptResult.Sent ? null : result.Error));
    }

    private static PersonalNotificationChannelDto ToDto(UserNotificationChannel channel) => new(
        channel.Id,
        channel.Type,
        ProjectSettingsRules.UrlIsSecret(channel.Type) ? ProjectSettingsRules.MaskUrl(channel.Target) : channel.Target,
        channel.SecretEncrypted is not null,
        PersonalChannelRules.Events(channel.Events),
        channel.CreatedAt);

    /// <summary>The audit record: the channel and type, never an address of a Slack or Teams channel or a secret.</summary>
    private static void AddChangeEvent(TevrinDbContext db, UserNotificationChannel channel, string change, ICurrentUser currentUser, DateTimeOffset now) =>
        db.AddHostEvent(EventTypes.NotificationChannelChanged, new { userId = channel.UserId, channelId = channel.Id, type = channel.Type.ToWire(), change }, currentUser.Actor, now);

    /// <summary>One <c>VALIDATION</c> error with the details of both checks, or <see langword="null"/> when both pass.</summary>
    private static DomainError? Combine(Result address, Result events)
    {
        if (address.IsSuccess && events.IsSuccess)
        {
            return null;
        }

        var details = (address.Error?.Details ?? []).Concat(events.Error?.Details ?? []).ToList();
        return new DomainError(ErrorCodes.Validation, "The channel is invalid.") { Details = details };
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Personal notification channel {ChannelId} ({ChannelType}) tested: {Result}")]
    private static partial void LogTested(ILogger logger, Guid channelId, Tevrin.Engine.Domain.Entities.NotificationChannelType channelType, DeliveryAttemptResult result);
}
