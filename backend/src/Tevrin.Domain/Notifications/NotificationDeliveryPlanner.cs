using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Domain.Notifications;

/// <summary>
/// Where a message goes, for de-duplication (§4.142 "No doubles"): the channel type and the normalised address (an email
/// address trimmed and in lower case; a URL with scheme and host in lower case, no default port and no trailing slash on
/// the path). A webhook is keyed on its URL and a hash of its signing secret, so two webhooks to one URL with different
/// secrets each get their signed message. Two deliveries with the same key are one message.
/// </summary>
public sealed record DeliveryAddress(NotificationChannelType Type, string Address)
{
    public static DeliveryAddress Of(NotificationChannelType type, string address, string? signingSecret = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        var normalised = type == NotificationChannelType.Email ? address.Trim().ToLowerInvariant() : NormaliseUrl(address);
        if (type == NotificationChannelType.Webhook)
        {
            var secretHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(signingSecret ?? string.Empty)));
            normalised = $"{normalised}#{secretHash}";
        }

        return new DeliveryAddress(type, normalised);
    }

    /// <summary>Scheme and host in lower case, the default port dropped, a trailing slash on the path trimmed; the query
    /// kept as is. A value that isn't an absolute URL is only trimmed.</summary>
    public static string NormaliseUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return trimmed;
        }

        var port = uri.IsDefaultPort ? string.Empty : $":{uri.Port.ToString(CultureInfo.InvariantCulture)}";
        return $"{uri.Scheme.ToLowerInvariant()}://{uri.IdnHost.ToLowerInvariant()}{port}{uri.AbsolutePath.TrimEnd('/')}{uri.Query}";
    }
}

/// <summary>A user who would receive the notification, as the planner sees them.</summary>
/// <param name="UserId">The user.</param>
/// <param name="Choice">Their effective rule for the event (<see cref="UserNotificationRules.Effective(NotificationType, IReadOnlyDictionary{NotificationRuleEvent, RuleChoice})"/>).</param>
/// <param name="Email">Their account address, or <see langword="null"/> when they can't get email (none, not verified, or
/// no SMTP).</param>
public sealed record PlannedRecipient(Guid UserId, RuleChoice Choice, string? Email);

/// <summary>A configured channel that receives the event: a project channel, or a recipient's personal channel.</summary>
/// <param name="Name">The delivery's <c>channel</c> value (e.g. <c>slack:&lt;id&gt;</c>, <c>personal:&lt;id&gt;</c>).</param>
/// <param name="Address">Where it sends.</param>
/// <param name="OwnerId">The user a personal channel belongs to; <see langword="null"/> for a project channel.</param>
public sealed record PlannedChannel(string Name, DeliveryAddress Address, Guid? OwnerId = null);

/// <summary>What a notification fans out to: in-app notices, and one delivery per distinct address.</summary>
public sealed record DeliveryPlan(IReadOnlyList<Guid> InApp, IReadOnlyList<PlannedChannel> Deliveries, IReadOnlyList<Guid> Digest);

/// <summary>
/// FR-591, FR-592 (1.1.0), §4.142: who gets one notification, and through what.
/// <list type="number">
/// <item>Users aren't told about their own actions: the actor is never a recipient (personal notifications, which are
/// about the user's own connection, still reach them).</item>
/// <item>In app: each recipient whose rule has it on.</item>
/// <item>Email at once: each recipient whose rule says "now" and who can get email, to their account address. "Digest":
/// nothing now; the daily digest lists it while it is unread.</item>
/// <item>Channels: every project channel subscribed to the event, and every personal channel that picked it whose owner is
/// in the personal audience (<see cref="PersonalAudience"/>): any member of the project, but for an actionable event only
/// the recipients, who can act on it.</item>
/// <item>No doubles: deliveries are grouped by channel type and address, and each address gets one message. A project
/// channel comes first, then account email, then personal channels.</item>
/// </list>
/// </summary>
public static class NotificationDeliveryPlanner
{
    /// <summary>The <c>channel</c> value of an email to a user's account address.</summary>
    public static string AccountEmailChannel(Guid userId) => $"account_email:{userId:D}";

    /// <summary>The <c>channel</c> value of a personal channel's delivery.</summary>
    public static string PersonalChannel(Guid channelId) => $"personal:{channelId:D}";

    public static DeliveryPlan Plan(
        IReadOnlyList<PlannedRecipient> recipients,
        IReadOnlyList<PlannedChannel> projectChannels,
        IReadOnlyList<PlannedChannel> personalChannels,
        Guid? actorUserId,
        IReadOnlyCollection<Guid>? personalAudience = null)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(projectChannels);
        ArgumentNullException.ThrowIfNull(personalChannels);
        var told = recipients.Where(r => actorUserId is not { } actor || r.UserId != actor).ToList();
        var toldIds = told.Select(r => r.UserId).ToHashSet();

        var candidates = new List<PlannedChannel>(projectChannels);
        candidates.AddRange(told
            .Where(r => r.Choice.Email == EmailDelivery.Now && !string.IsNullOrWhiteSpace(r.Email))
            .Select(r => new PlannedChannel(AccountEmailChannel(r.UserId), DeliveryAddress.Of(NotificationChannelType.Email, r.Email!), r.UserId)));
        var audience = personalAudience is null
            ? toldIds
            : personalAudience.Where(id => actorUserId is not { } actor || id != actor).ToHashSet();
        candidates.AddRange(personalChannels.Where(c => c.OwnerId is { } owner && audience.Contains(owner)));

        var seen = new HashSet<DeliveryAddress>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var deliveries = candidates.Where(c => seen.Add(c.Address) && names.Add(c.Name)).ToList();
        return new DeliveryPlan(
            [.. told.Where(r => r.Choice.InApp).Select(r => r.UserId).Distinct()],
            deliveries,
            [.. told.Where(r => r.Choice.Email == EmailDelivery.Digest).Select(r => r.UserId).Distinct()]);
    }

    /// <summary>
    /// FR-592: whether a user's own delivery (account email, personal channel) of a project notification may still go out,
    /// checked at every attempt: they are still a member (<paramref name="role"/> not <see langword="null"/>), and for an
    /// actionable event still have the role that acts on it (Owner). Otherwise it is skipped, so no approve or reject link
    /// reaches someone who can no longer use it.
    /// </summary>
    public static bool MayStillReceive(NotificationType type, Access.ProjectRole? role) =>
        role is { } current
        && (NotificationRuleCatalog.For(NotificationRuleCatalog.ForType(type)).RequiredRole is not { } required || current == required);

    /// <summary>
    /// FR-592: whose personal channels may receive a notification. A personal notification (FR-92) and an actionable one
    /// (<see cref="NotificationRuleCatalog.IsActionable"/>) reach only its <paramref name="recipients"/>; any other reaches
    /// every <paramref name="members"/> of the project, whatever their role.
    /// </summary>
    public static IReadOnlyCollection<Guid> PersonalAudience(NotificationType type, IEnumerable<Guid> recipients, IEnumerable<Guid> members)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(members);
        return NotificationRules.IsPersonal(type) || NotificationRuleCatalog.IsActionable(type)
            ? recipients.ToHashSet()
            : recipients.Concat(members).ToHashSet();
    }

    /// <summary>Whether a personal channel subscribed to <paramref name="events"/> (rule event wire values) receives a
    /// notification of <paramref name="type"/>: it picked the type's rule event.</summary>
    public static bool PersonalChannelReceives(NotificationType type, IEnumerable<string> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var wire = NotificationRuleCatalog.ForType(type).ToWire();
        return events.Any(e => e == wire);
    }
}
