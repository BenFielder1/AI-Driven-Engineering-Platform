using Tevrin.Domain.Common;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Notifications;

/// <summary>
/// FR-592 (1.1.0), §5 <c>user_notification_channels</c>: a user's personal channels. At most <see cref="MaxChannels"/>
/// per user (the next one is 409 <c>LIMIT_EXCEEDED</c>). Addresses and secrets follow the project channel rules
/// (<see cref="ProjectSettingsRules.ValidateChannels"/>, <see cref="ProjectSettingsRules.PlanChannel"/>): an email
/// address, or an https URL whose Slack or Teams form is stored encrypted, and a webhook signing secret. The events are
/// rule events (<see cref="NotificationRuleEvent"/>), each at most once; none picked (§4.142's default) receives nothing.
/// </summary>
public static class PersonalChannelRules
{
    public const int MaxChannels = 5;

    public const string EventsField = "events";

    /// <summary>The address and secret checks of a project channel, with fields named as this API names them.</summary>
    public static Result ValidateAddress(ChannelCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var result = ProjectSettingsRules.ValidateChannels([candidate]);
        if (result.IsSuccess)
        {
            return result;
        }

        var details = result.Error!.Details.Select(d => d.StartsWith("channels[0].", StringComparison.Ordinal) ? d["channels[0].".Length..] : d).ToList();
        return Result.Failure(new DomainError(ErrorCodes.Validation, "The channel is invalid.") { Details = details });
    }

    /// <summary>The events to store (wire values, in catalog order), or <c>VALIDATION</c> for a repeated or unknown one.</summary>
    public static Result<IReadOnlyList<string>> CheckEvents(IReadOnlyList<NotificationRuleEvent>? events)
    {
        var list = events ?? [];
        var problems = new List<string>();
        if (list.Any(e => !Enum.IsDefined(e)))
        {
            problems.Add($"{EventsField}: Unknown event.");
        }

        if (list.Distinct().Count() != list.Count)
        {
            problems.Add($"{EventsField}: An event is listed twice.");
        }

        if (problems.Count > 0)
        {
            return Result.Failure<IReadOnlyList<string>>(new DomainError(ErrorCodes.Validation, "The channel is invalid.") { Details = problems });
        }

        var picked = list.ToHashSet();
        return Result.Success<IReadOnlyList<string>>([.. NotificationRuleCatalog.All.Where(d => picked.Contains(d.Event)).Select(d => d.Event.ToWire())]);
    }

    /// <summary>A user with <paramref name="existing"/> channels may add another while under <see cref="MaxChannels"/>.</summary>
    public static Result CanAdd(int existing) =>
        existing < MaxChannels
            ? Result.Success()
            : Result.Failure(new DomainError(ErrorCodes.LimitExceeded, $"You can have at most {MaxChannels} personal channels. Remove one first."));

    /// <summary>The stored events as rule events (unknown values, e.g. from a later version, are left out).</summary>
    public static IReadOnlyList<NotificationRuleEvent> Events(IEnumerable<string> stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return [.. stored.Select(e => EnumStrings.TryParse<NotificationRuleEvent>(e, out var value) ? (NotificationRuleEvent?)value : null).OfType<NotificationRuleEvent>()];
    }
}
