using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Notifications;

/// <summary>A choice in a rules update: the event and what the user picked.</summary>
public sealed record RuleChoiceInput(NotificationRuleEvent Event, bool InApp, EmailDelivery Email);

/// <summary>Whether a user can get notification email, or what is missing (§4.142: "its column says what is missing").</summary>
public enum NotificationEmailStatus
{
    Ready,
    SmtpNotConfigured,
    AddressNotVerified,
}

/// <summary>
/// FR-591 (1.1.0), §4.142, §5 <c>user_notification_rules</c>: a user's choices per event. Only choices that differ from
/// the default are stored, so a user with no rows has §4.142's defaults and a later change of a default reaches them.
/// Security events can't be changed. The mute list of 1.0.0 maps onto the rules: a muted type is "off" in every channel
/// (in app and email), and the old preferences route reads the types whose in-app notice is off.
/// </summary>
public static class UserNotificationRules
{
    public const string RulesField = "rules";

    /// <summary>The user's choice for <paramref name="ruleEvent"/>: the stored one, else the default. Security events
    /// always have their default.</summary>
    public static RuleChoice Effective(NotificationRuleEvent ruleEvent, IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>? stored)
    {
        var definition = NotificationRuleCatalog.For(ruleEvent);
        return !definition.Locked && stored is not null && stored.TryGetValue(ruleEvent, out var choice) ? choice : definition.Default;
    }

    /// <summary>The user's choice for a notification of <paramref name="type"/>.</summary>
    public static RuleChoice Effective(NotificationType type, IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>? stored) =>
        Effective(NotificationRuleCatalog.ForType(type), stored);

    /// <summary>
    /// A <c>PUT /api/me/notification-rules</c> body: the whole table, so an event left out goes back to its default. Every
    /// event at most once; a Security event only with its default; "digest" only with the in-app notice on (the digest lists
    /// unread in-app notices). Returns the rows to store (the choices that differ from
    /// the default), or one <c>VALIDATION</c> error.
    /// </summary>
    public static Result<IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>> CheckUpdate(IReadOnlyList<RuleChoiceInput>? rules)
    {
        var problems = new List<string>();
        var seen = new HashSet<NotificationRuleEvent>();
        var stored = new Dictionary<NotificationRuleEvent, RuleChoice>();
        var list = rules ?? [];
        for (var i = 0; i < list.Count; i++)
        {
            var rule = list[i];
            var field = $"{RulesField}[{i}]";
            if (rule is null || !Enum.IsDefined(rule.Event) || !Enum.IsDefined(rule.Email))
            {
                problems.Add($"{field}: Unknown event or email choice.");
                continue;
            }

            if (!seen.Add(rule.Event))
            {
                problems.Add($"{field}.event: {rule.Event.ToWire()} is listed twice.");
                continue;
            }

            var definition = NotificationRuleCatalog.For(rule.Event);
            var choice = new RuleChoice(rule.InApp, rule.Email);
            if (definition.Locked && choice != definition.Default)
            {
                problems.Add($"{field}.event: Security notices are always on, in app and by email.");
                continue;
            }

            if (!choice.InApp && choice.Email == EmailDelivery.Digest)
            {
                problems.Add($"{field}.email: The digest lists in-app notices: turn the in-app notice on, or choose now or off.");
                continue;
            }

            if (choice != definition.Default)
            {
                stored[rule.Event] = choice;
            }
        }

        return problems.Count > 0
            ? Result.Failure<IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>>(new DomainError(ErrorCodes.Validation, "The notification rules are invalid.") { Details = problems })
            : Result.Success<IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>>(stored);
    }

    /// <summary>§4.142: "choices a user muted in 1.0.0 become off in every channel for that event".</summary>
    public static RuleChoice Muted { get; } = new(false, EmailDelivery.Off);

    /// <summary>The old preferences route's <c>mutedTypes</c>: the notification types whose in-app notice is off.</summary>
    public static IReadOnlyList<NotificationType> MutedTypes(IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>? stored) =>
        [.. NotificationRules.All.Where(type => !Effective(type, stored).InApp).Order()];

    /// <summary>
    /// The old preferences route's <c>PUT</c>, mapped onto the rules: a muted type is "off" in every channel; a type no
    /// longer muted gets its in-app notice back (and its default email, if email was off too); other events are kept.
    /// Returns the rows to store.
    /// </summary>
    public static IReadOnlyDictionary<NotificationRuleEvent, RuleChoice> ApplyMutedTypes(
        IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>? stored, IEnumerable<NotificationType> mutedTypes)
    {
        ArgumentNullException.ThrowIfNull(mutedTypes);
        var muted = mutedTypes.ToHashSet();
        var result = new Dictionary<NotificationRuleEvent, RuleChoice>();
        foreach (var definition in NotificationRuleCatalog.All.Where(d => !d.Locked))
        {
            var current = Effective(definition.Event, stored);
            var next = current;
            if (NotificationRuleCatalog.TypeOf(definition.Event) is { } type)
            {
                if (muted.Contains(type))
                {
                    next = Muted;
                }
                else if (!current.InApp)
                {
                    next = current.Email == EmailDelivery.Off ? definition.Default with { InApp = true } : current with { InApp = true };
                }
            }

            if (next != definition.Default)
            {
                result[definition.Event] = next;
            }
        }

        return result;
    }

    /// <summary>Whether email can reach the user: SMTP is set up and the account's address is verified.</summary>
    public static NotificationEmailStatus EmailStatus(bool smtpConfigured, bool emailVerified) =>
        !smtpConfigured ? NotificationEmailStatus.SmtpNotConfigured
        : !emailVerified ? NotificationEmailStatus.AddressNotVerified
        : NotificationEmailStatus.Ready;
}
