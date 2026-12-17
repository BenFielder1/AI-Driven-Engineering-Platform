using Tevrin.Domain.Notifications;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Domain.Entities;

/// <summary>
/// FR-591 (1.1.0), §5 <c>user_notification_rules</c>: one of a user's choices for an event, stored only when it differs
/// from §4.142's default (<see cref="UserNotificationRules"/>). Unique per (user, event). Deleted with the user. Replaces
/// the mute list of <see cref="UserNotificationPreferences"/>, whose rows were converted by the M123 migration.
/// </summary>
public sealed class UserNotificationRule
{
    public Guid UserId { get; set; }

    public NotificationRuleEvent Event { get; set; }

    public bool InApp { get; set; }

    public EmailDelivery Email { get; set; }
}

/// <summary>
/// FR-592 (1.1.0), §5 <c>user_notification_channels</c>: a personal channel (at most 5 per user) that receives the
/// <see cref="Events"/> the user picked from every project they belong to. Address and secret as a project channel's
/// (<see cref="NotificationChannelConfig"/>): the secret is a webhook's signing key or a Slack/Teams incoming-webhook URL,
/// encrypted with Data Protection; <see cref="Target"/> then holds the masked display form. Deleted with the user.
/// </summary>
public sealed class UserNotificationChannel
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public NotificationChannelType Type { get; set; }

    public string Target { get; set; } = string.Empty;

    public string? SecretEncrypted { get; set; }

    /// <summary>Rule event wire values (<see cref="NotificationRuleEvent"/>), a jsonb array.</summary>
    public List<string> Events { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The channel as the senders take it.</summary>
    public NotificationChannelConfig ToConfig() => new(Id, Type, Target, SecretEncrypted, Events);
}
