using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-47 fan-out of one logical notification (<c>&lt;type&gt;:&lt;source&gt;</c>), idempotent under redelivery:
/// <list type="number">
/// <item>gate notifications of a gate that is no longer pending are dropped (it was decided before the job ran);</item>
/// <item>a <c>gate_required</c> spec, plan or pre-release gate gets its one-click link pair (FR-48);</item>
/// <item>the recipients (<see cref="NotificationRules.Recipients"/>: Owners (FR-613: of an app's workspace, the app's owner), members, or Owners plus the importer of a failed
/// tracker import, FR-193; for a personal notification, FR-92, its one user) are planned by
/// <see cref="NotificationDeliveryPlanner"/> with their notification rules (FR-591, §4.142): the actor isn't told; an in-app
/// notification for each whose rule has it on — unique per (user, key), so a redelivered job adds nothing; an email at once
/// to the account address of each whose rule says "now" and who can get email (SMTP and a verified address; a personal
/// notification's email needs only the address, as in 1.0.0);</item>
/// <item>each project channel subscribed to the type (none for a personal notification) and each personal channel that
/// picked the event (FR-592) of any project member, or for an actionable event (approve or reject) of a recipient — one delivery row per address, so a personal and a project channel with the
/// same address send one message; unique per (key, channel);</item>
/// </list>
/// all in one transaction; then the new deliveries get their first attempt. Delivery failures are recorded on the
/// deliveries and retried by the sweep (FR-49); they never fail the job.
/// </summary>
public sealed partial class NotificationJobHandler(
    TevrinDbContext db,
    NotificationComposer composer,
    ApprovalLinkService approvalLinks,
    NotificationDispatcher dispatcher,
    IEmailTransport email,
    ISecretProtector secrets,
    TimeProvider time,
    ILogger<NotificationJobHandler> logger) : IJobHandler
{
    private const int FirstAttemptBatch = 50;

    public async Task HandleAsync(JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        NotificationJobPayload payload;
        try
        {
            payload = TevrinJson.Deserialize<NotificationJobPayload>(job.Payload);
        }
        catch (JsonException ex)
        {
            throw new JobFailedException($"Unreadable notification payload: {ex.Message}", transient: false);
        }

        var key = NotificationRules.Key(payload.Type, payload.SourceId);
        var composed = await composer.ComposeAsync(payload.ProjectId, payload.Type, payload.SourceId, cancellationToken);
        if (composed is null)
        {
            LogSkipped(logger, key, "its project, gate or event no longer exists");
            return;
        }

        if (composed.Gate is { Status: not GateStatus.Pending })
        {
            LogSkipped(logger, key, "the gate is no longer pending");
            return;
        }

        if (!composed.Notifies)
        {
            LogSkipped(logger, key, "the event is recorded without a notification");
            return;
        }

        if (payload.Type == NotificationType.BudgetExceeded && payload.ProjectId is { } budgetProject
            && !await IsFirstRefusalOfBudgetAsync(budgetProject, payload.SourceId, cancellationToken))
        {
            LogSkipped(logger, key, "the used-up token budget was already reported and hasn't changed since");
            return;
        }

        var now = time.GetUtcNow();
        if (payload.Type == NotificationType.GateRequired && composed.Gate is { } gate)
        {
            await approvalLinks.EnsureLinksAsync(gate, now, cancellationToken);
        }

        var plan = await PlanAsync(composed, cancellationToken);
        var added = await AddInAppAsync(composed, plan.InApp, now, cancellationToken);
        var deliveries = await AddDeliveriesAsync(composed, plan.Deliveries, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        LogFannedOut(logger, key, added, deliveries);

        try
        {
            await dispatcher.DeliverDueAsync(key, FirstAttemptBatch, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The deliveries are saved; the sweep retries them.
            LogFirstAttemptFailed(logger, ex, key);
        }
    }

    /// <summary>
    /// <see cref="NotificationRules.NotifiesBudgetExceeded"/> for the <c>BUDGET_EXCEEDED</c> event <paramref name="eventId"/>:
    /// finds the project's previous refusal (events are ordered by time, then by their time-ordered v7 id) and the token
    /// budget changes (<c>PROJECT_UPDATED</c> with <c>tokenBudget</c> in <c>changes</c>) since it.
    /// </summary>
    private async Task<bool> IsFirstRefusalOfBudgetAsync(Guid projectId, Guid eventId, CancellationToken cancellationToken)
    {
        var at = await db.Events.AsNoTracking().Where(e => e.Id == eventId).Select(e => (DateTimeOffset?)e.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (at is not { } current)
        {
            return true;
        }

        var earlier = await db.Events.AsNoTracking()
            .Where(e => e.ProjectId == projectId && e.Type == EventTypes.BudgetExceeded && e.Id != eventId && e.CreatedAt <= current)
            .OrderByDescending(e => e.CreatedAt)
            .Take(20)
            .Select(e => new { e.Id, e.CreatedAt })
            .ToListAsync(cancellationToken);
        var previous = earlier.FirstOrDefault(e => e.CreatedAt < current || e.Id.CompareTo(eventId) < 0);
        if (previous is null)
        {
            return true;
        }

        var updates = await db.Events.AsNoTracking()
            .Where(e => e.ProjectId == projectId && e.Type == EventTypes.ProjectUpdated && e.CreatedAt >= previous.CreatedAt && e.CreatedAt <= current)
            .Select(e => new { e.CreatedAt, e.Payload })
            .ToListAsync(cancellationToken);
        var budgetChanges = updates.Where(u => ChangesTokenBudget(u.Payload)).Select(u => u.CreatedAt);
        return NotificationRules.NotifiesBudgetExceeded(previous.CreatedAt, budgetChanges);
    }

    /// <summary>Whether a <c>PROJECT_UPDATED</c> payload lists <c>tokenBudget</c> in its <c>changes</c>.</summary>
    private static bool ChangesTokenBudget(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("changes", out var changes)
                && changes.ValueKind == JsonValueKind.Array
                && changes.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "tokenBudget");
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Who gets the notification: the project's Owners or members, or the one user of a personal notification.</summary>
    private async Task<List<Guid>> RecipientsAsync(ComposedNotification composed, CancellationToken cancellationToken)
    {
        var scope = NotificationRules.Recipients(composed.Type);
        if (scope == RecipientScope.ConnectionOwner)
        {
            return composed.RecipientUserId is { } userId && await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId, cancellationToken)
                ? [userId]
                : [];
        }

        // FR-613: what needs an Owner of an app's workspace goes to the app's owner (still a user).
        if (scope == RecipientScope.Owners && composed.AppOwnerUserId is { } appOwner)
        {
            return await db.Users.AsNoTracking().AnyAsync(u => u.Id == appOwner, cancellationToken) ? [appOwner] : [];
        }

        // FR-193: OwnersAndUser adds the user the event names (the importer) while they are still a member, whatever their role.
        var extra = scope == RecipientScope.OwnersAndUser ? composed.RecipientUserId : null;
        return await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == composed.ProjectId && (scope == RecipientScope.AllMembers || m.Role == ProjectRole.Owner || m.UserId == extra))
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    /// <summary>FR-591, FR-592, §4.142: who gets the notification in app, and the deliveries (one per address).</summary>
    private async Task<DeliveryPlan> PlanAsync(ComposedNotification composed, CancellationToken cancellationToken)
    {
        var recipientIds = await RecipientsAsync(composed, cancellationToken);
        var personal = NotificationRules.IsPersonal(composed.Type);
        var rules = await NotificationRuleStore.LoadManyAsync(db, recipientIds, cancellationToken);
        var accounts = recipientIds.Count == 0
            ? []
            : await db.Users.AsNoTracking()
                .Where(u => recipientIds.Contains(u.Id))
                .Select(u => new { u.Id, u.Email, u.EmailConfirmed })
                .ToListAsync(cancellationToken);
        var recipients = accounts.Select(u => new PlannedRecipient(
                u.Id,
                UserNotificationRules.Effective(composed.Type, rules.GetValueOrDefault(u.Id)),
                personal || (email.IsConfigured && u.EmailConfirmed) ? u.Email : null))
            .ToList();

        var projectChannels = new List<PlannedChannel>();
        if (!personal && composed.ProjectId is { } projectId)
        {
            var configured = await db.ProjectNotificationSettings.AsNoTracking()
                .Where(s => s.ProjectId == projectId)
                .Select(s => s.Channels)
                .FirstOrDefaultAsync(cancellationToken) ?? [];
            projectChannels.AddRange(configured
                .Where(c => NotificationRules.ChannelReceives(composed.Type, c.Events))
                .Select(c => new PlannedChannel(NotificationDispatcher.ChannelName(c), AddressOf(c))));
        }

        // FR-592: personal channels hear from every project their owner belongs to, but an actionable event only reaches
        // the recipients, who can act on it.
        var members = personal || NotificationRuleCatalog.IsActionable(composed.Type) || composed.ProjectId is not { } memberProject
            ? []
            : await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == memberProject).Select(m => m.UserId).ToListAsync(cancellationToken);
        var audience = NotificationDeliveryPlanner.PersonalAudience(composed.Type, recipientIds, members);
        var owned = audience.Count == 0
            ? []
            : await db.UserNotificationChannels.AsNoTracking()
                .Where(c => audience.Contains(c.UserId))
                .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
                .ToListAsync(cancellationToken);
        var personalChannels = owned
            .Where(c => NotificationDeliveryPlanner.PersonalChannelReceives(composed.Type, c.Events))
            .Select(c => new PlannedChannel(NotificationDeliveryPlanner.PersonalChannel(c.Id), AddressOf(c.ToConfig()), c.UserId))
            .ToList();

        return NotificationDeliveryPlanner.Plan(recipients, projectChannels, personalChannels, personal ? null : composed.ActorUserId, audience);
    }

    /// <summary>
    /// Where a channel sends, for de-duplication: the email address or webhook URL, or the Slack/Teams incoming-webhook URL
    /// (its secret). A secret that can't be read is a distinct address, so it is never merged with another channel.
    /// </summary>
    private DeliveryAddress AddressOf(NotificationChannelConfig channel)
    {
        if (ProjectSettingsRules.UrlIsSecret(channel.Type))
        {
            return channel.SecretEncrypted is { } encrypted && secrets.TryUnprotect(encrypted, out var url) && !string.IsNullOrWhiteSpace(url)
                ? DeliveryAddress.Of(channel.Type, url)
                : new DeliveryAddress(channel.Type, $"unreadable:{channel.Id:D}");
        }

        if (channel.Type == NotificationChannelType.Webhook)
        {
            // Keyed on the URL and its signing secret: webhooks with different secrets each get their signed message.
            var secret = channel.SecretEncrypted is { } encryptedKey && secrets.TryUnprotect(encryptedKey, out var key) ? key : $"unreadable:{channel.Id:D}";
            return DeliveryAddress.Of(channel.Type, channel.Target, secret);
        }

        return DeliveryAddress.Of(channel.Type, channel.Target);
    }

    private async Task<int> AddInAppAsync(ComposedNotification composed, IReadOnlyList<Guid> recipients, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (recipients.Count == 0)
        {
            return 0;
        }

        var key = composed.Key;
        var already = (await db.Notifications.AsNoTracking()
                .Where(n => n.NotificationKey == key && recipients.Contains(n.UserId))
                .Select(n => n.UserId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var added = 0;
        foreach (var userId in recipients)
        {
            if (already.Contains(userId))
            {
                continue;
            }

            db.Notifications.Add(new Notification
            {
                UserId = userId,
                ProjectId = composed.ProjectId,
                Type = composed.Type.ToWire(),
                Title = composed.Text.Title,
                Body = composed.Text.Body,
                Link = composed.LinkPath,
                NotificationKey = key,
                CreatedAt = now,
            });
            added++;
        }

        return added;
    }

    private async Task<int> AddDeliveriesAsync(ComposedNotification composed, IReadOnlyList<PlannedChannel> planned, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (planned.Count == 0)
        {
            return 0;
        }

        var key = composed.Key;
        var existing = (await db.NotificationDeliveries.AsNoTracking()
                .Where(d => d.NotificationKey == key)
                .Select(d => d.Channel)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var channel in planned.Select(p => p.Name).Where(c => !existing.Contains(c)))
        {
            db.NotificationDeliveries.Add(new NotificationDelivery
            {
                ProjectId = composed.ProjectId,
                NotificationKey = key,
                Channel = channel,
                Status = NotificationDeliveryStatus.Pending,
                NextAttemptAt = now,
                CreatedAt = now,
            });
            added++;
        }

        return added;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Notification {NotificationKey} skipped: {Reason}.")]
    private static partial void LogSkipped(ILogger logger, string notificationKey, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Notification {NotificationKey}: {InApp} in-app notification(s), {Deliveries} channel delivery(ies) added.")]
    private static partial void LogFannedOut(ILogger logger, string notificationKey, int inApp, int deliveries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "First delivery attempt of notification {NotificationKey} failed; the sweep retries it.")]
    private static partial void LogFirstAttemptFailed(ILogger logger, Exception exception, string notificationKey);
}
