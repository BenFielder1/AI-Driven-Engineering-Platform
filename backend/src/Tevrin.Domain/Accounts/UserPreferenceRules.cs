using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Triggers;

namespace Tevrin.Domain.Accounts;

/// <summary>FR-590: the colour theme a user picks in Settings → Appearance (wire <c>light</c>, <c>dark</c>,
/// <c>system</c>; the values the web app already kept in <c>tevrin.theme</c>).</summary>
public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>FR-590, FR-570: how much a run's timeline shows (wire <c>summary</c>, <c>detailed</c>; the values the web app
/// kept in local storage).</summary>
public enum TimelineVerbosity
{
    Detailed,
    Summary,
}

/// <summary>A user's preferences as the rules see them.</summary>
public sealed record UserPreferenceValues(ThemePreference Theme, TimelineVerbosity TimelineVerbosity, string? TimeZone);

/// <summary>
/// FR-590 (1.1.0), §5 <c>user_preferences</c>: theme, timeline verbosity and time zone, stored per user so they follow
/// the user between browsers. A user with no row has <see cref="Defaults"/> (theme <c>system</c>, verbosity
/// <c>detailed</c>, no time zone: the browser's is used, and §4.142's digest uses UTC). A time zone is an IANA id
/// (<c>Europe/London</c>, <c>UTC</c>); Windows ids and unknown ids are 400 <c>VALIDATION</c> on <c>timeZone</c>.
/// </summary>
public static class UserPreferenceRules
{
    public const string ThemeField = "theme";
    public const string TimelineVerbosityField = "timelineVerbosity";
    public const string TimeZoneField = "timeZone";

    /// <summary>The longest time zone id kept (as a schedule's, <see cref="ScheduleRules.MaxTimezoneLength"/>).</summary>
    public const int MaxTimeZoneLength = ScheduleRules.MaxTimezoneLength;

    public static UserPreferenceValues Defaults { get; } = new(ThemePreference.System, TimelineVerbosity.Detailed, null);

    /// <summary>The values to store, or one <c>VALIDATION</c> error listing every bad field. A missing theme or verbosity
    /// (<see langword="null"/>) is required; an empty or <see langword="null"/> time zone clears it.</summary>
    public static Result<UserPreferenceValues> Check(ThemePreference? theme, TimelineVerbosity? verbosity, string? timeZone)
    {
        var details = new List<string>();
        if (theme is not { } chosenTheme || !Enum.IsDefined(chosenTheme))
        {
            details.Add($"{ThemeField}: Choose light, dark or system.");
        }

        if (verbosity is not { } chosenVerbosity || !Enum.IsDefined(chosenVerbosity))
        {
            details.Add($"{TimelineVerbosityField}: Choose summary or detailed.");
        }

        var zone = string.IsNullOrWhiteSpace(timeZone) ? null : timeZone.Trim();
        if (zone is not null && !ScheduleRules.TryZone(zone, out _))
        {
            details.Add($"{TimeZoneField}: Use an IANA time zone, such as Europe/London.");
        }

        return details.Count > 0
            ? Result.Failure<UserPreferenceValues>(new DomainError(ErrorCodes.Validation, "One or more preferences are invalid.") { Details = details })
            : Result.Success(new UserPreferenceValues(theme!.Value, verbosity!.Value, zone));
    }
}
