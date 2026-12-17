using System.ComponentModel.DataAnnotations;
using Tevrin.Domain.Access;
using Tevrin.Domain.Notifications;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-591: one event of the caller's notification table: the current choice (<c>inApp</c>, <c>email</c>: off, now or
/// digest), §4.142's default, and <c>locked</c> for Security events, which are always on in app and by email.
/// <c>actionable</c> events ask for a decision (approve or reject, answer, merge): they reach only members with
/// <c>requiredRole</c> (e.g. <c>owner</c>: "Owners only"), on every channel, personal channels included; other events reach
/// a personal channel from every project its owner belongs to.
/// </summary>
public sealed record NotificationRuleDto(
    NotificationRuleEvent Event,
    bool InApp,
    EmailDelivery Email,
    bool DefaultInApp,
    EmailDelivery DefaultEmail,
    bool Locked,
    bool Actionable,
    ProjectRole? RequiredRole);

/// <summary>FR-591: a group of the table (waiting_for_you, runs, releases_and_deployments, connections_and_account, security), in display order.</summary>
public sealed record NotificationRuleGroupDto(NotificationRuleGroup Group, IReadOnlyList<NotificationRuleDto> Events);

/// <summary>
/// FR-591, §4.142: the caller's whole notification table, so the page needs no list of its own. <c>emailStatus</c> says
/// whether email can reach the caller (<c>ready</c>) or what is missing (<c>smtp_not_configured</c>,
/// <c>address_not_verified</c>); choices are kept either way. <c>digestHour</c> is the local hour of the daily digest (in
/// the time zone of the caller's preferences, else UTC). <c>maxPersonalChannels</c> is FR-592's limit.
/// </summary>
public sealed record NotificationRulesDto(
    IReadOnlyList<NotificationRuleGroupDto> Groups,
    NotificationEmailStatus EmailStatus,
    int DigestHour,
    int MaxPersonalChannels);

/// <summary>One choice of a rules update.</summary>
public sealed record NotificationRuleInput
{
    public required NotificationRuleEvent Event { get; init; }

    public required bool InApp { get; init; }

    public required EmailDelivery Email { get; init; }
}

/// <summary>FR-591: replaces the caller's table. An event left out goes back to its default; Security events only accept their default.</summary>
public sealed record UpdateNotificationRulesRequest
{
    [MaxLength(NotificationRuleLimits.MaxRules)]
    public required IReadOnlyList<NotificationRuleInput> Rules { get; init; }
}

/// <summary>
/// FR-592: a personal channel. Secrets are never returned, only <c>hasSecret</c>. For <c>email</c> and <c>webhook</c>,
/// <c>target</c> is the address or URL; for <c>slack</c> and <c>teams</c>, the incoming-webhook URL is the secret and
/// <c>target</c> is its masked form (<c>hooks.slack.com/…</c>). <c>events</c> are the rule events it receives from every
/// project the caller belongs to.
/// </summary>
public sealed record PersonalNotificationChannelDto(
    Guid Id,
    NotificationChannelType Type,
    string Target,
    bool HasSecret,
    IReadOnlyList<NotificationRuleEvent> Events,
    DateTimeOffset CreatedAt);

/// <summary>FR-592: the caller's personal channels, oldest first, and how many they may have.</summary>
public sealed record PersonalNotificationChannelsDto(IReadOnlyList<PersonalNotificationChannelDto> Channels, int MaxChannels);

/// <summary>
/// FR-592: a new personal channel. As a project channel: <c>target</c> is the email address (email) or https URL
/// (webhook); <c>secret</c> is the webhook's signing secret, or the https incoming-webhook URL of a Slack or Teams channel.
/// </summary>
public sealed record CreatePersonalNotificationChannelRequest
{
    public required NotificationChannelType Type { get; init; }

    [MaxLength(NotificationRuleLimits.UrlMaxLength)]
    public string? Target { get; init; }

    [MaxLength(NotificationRuleLimits.UrlMaxLength)]
    public string? Secret { get; init; }

    [MaxLength(NotificationRuleLimits.MaxRules)]
    public required IReadOnlyList<NotificationRuleEvent> Events { get; init; }
}

/// <summary>
/// FR-592: a change to a personal channel; the type stays. Omitted fields are kept: <c>target</c>, the saved secret
/// (unless <c>secret</c> or <c>clearSecret</c> is sent) and <c>events</c>.
/// </summary>
public sealed record UpdatePersonalNotificationChannelRequest
{
    [MaxLength(NotificationRuleLimits.UrlMaxLength)]
    public string? Target { get; init; }

    [MaxLength(NotificationRuleLimits.UrlMaxLength)]
    public string? Secret { get; init; }

    public bool ClearSecret { get; init; }

    [MaxLength(NotificationRuleLimits.MaxRules)]
    public IReadOnlyList<NotificationRuleEvent>? Events { get; init; }
}

/// <summary>FR-592: the outcome of a test message. <c>error</c> is a short reason when it wasn't sent (never a URL or secret).</summary>
public sealed record PersonalNotificationChannelTestDto(bool Sent, string? Error);

/// <summary>Request limits of the rules and personal channel routes.</summary>
public static class NotificationRuleLimits
{
    /// <summary>More than every event, so a whole table always fits.</summary>
    public const int MaxRules = 64;

    public const int UrlMaxLength = 2048;
}
