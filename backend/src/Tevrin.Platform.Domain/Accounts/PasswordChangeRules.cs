using System.Globalization;

namespace Tevrin.Platform.Domain.Accounts;

/// <summary>FR-588: what the Change password page does for a person.</summary>
public enum PasswordChangeMode
{
    /// <summary>The account has a password: the current one is asked for.</summary>
    Change,

    /// <summary>The account signs in only through a Git host: it may set a first password, with no current one.</summary>
    SetFirst,
}

/// <summary>Where the Change password page sends a person before showing the form.</summary>
public enum PasswordPageAccess
{
    /// <summary>Signed in to <c>auth</c> within <see cref="PasswordChangeRules.RecentSignIn"/>: the form.</summary>
    Allowed,

    /// <summary>Not signed in, or signed in too long ago: sign in again first, then come back.</summary>
    SignInAgain,
}

/// <summary>
/// FR-588 (1.1.0), D-1.1.0-21: passwords change on <c>auth</c> only, at <c>/account/password</c>. The person must have
/// signed in to <c>auth</c> within the last 10 minutes (the session's <c>auth_time</c>); an older sign-in, or none, is
/// sent to sign in again and comes back. An account with a password gives the current one; one without (Git-host sign-in
/// only) sets a first one. On success every other session and refresh token of the account ends.
/// </summary>
public static class PasswordChangeRules
{
    /// <summary>How recent the sign-in must be.</summary>
    public static readonly TimeSpan RecentSignIn = TimeSpan.FromMinutes(10);

    /// <summary>A sign-in time a little ahead of this host's clock (another replica's) still counts as now.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(1);

    /// <summary>Whether the page may show its form, from the session's <c>auth_time</c> claim (Unix seconds).</summary>
    public static PasswordPageAccess Access(string? authTimeClaim, DateTimeOffset now) =>
        AuthTime(authTimeClaim) is { } signedInAt && IsRecent(signedInAt, now) ? PasswordPageAccess.Allowed : PasswordPageAccess.SignInAgain;

    /// <summary>Whether a sign-in at <paramref name="signedInAt"/> is within <see cref="RecentSignIn"/> of
    /// <paramref name="now"/> (10 minutes is still recent; 10 minutes and a second isn't).</summary>
    public static bool IsRecent(DateTimeOffset signedInAt, DateTimeOffset now) =>
        signedInAt <= now + ClockSkew && now - signedInAt <= RecentSignIn;

    /// <summary>The sign-in time of an <c>auth_time</c> claim, or <see langword="null"/> when it is missing or malformed.</summary>
    public static DateTimeOffset? AuthTime(string? authTimeClaim) =>
        long.TryParse(authTimeClaim, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
        && seconds is > 0 and < 253_402_300_800 // before year 10000
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;

    public static PasswordChangeMode Mode(bool hasPassword) => hasPassword ? PasswordChangeMode.Change : PasswordChangeMode.SetFirst;

    /// <summary>The <c>/account/signin</c> link that comes back to the page after signing in again.</summary>
    public static string SignInAgainUrl() =>
        "/account/signin?ReturnUrl=" + Uri.EscapeDataString(SignInTicketRules.AccountPasswordPath);
}
