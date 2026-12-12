namespace Tevrin.Auth.Account;

/// <summary>
/// FR-532, §4.123 (pure): a sign-in page's <c>ReturnUrl</c> is followed only when it is a local
/// <c>/connect/authorize?…</c> URL, the authorization request the page interrupted. Anything else (another host, a
/// protocol-relative or backslash URL, control characters, another local path) isn't followed: the page says
/// "You're signed in" and links to the web app instead.
/// </summary>
public static class AuthReturnUrls
{
    /// <summary>The only return URLs a page follows start with this.</summary>
    public const string AuthorizePrefix = "/connect/authorize?";

    /// <summary>The longest return URL kept (an authorization request with PKCE, state and nonce is well under it).</summary>
    public const int MaxLength = 4096;

    public static bool IsAuthorizeRequest(string? returnUrl) =>
        returnUrl is { Length: > 0 and <= MaxLength }
        && returnUrl.StartsWith(AuthorizePrefix, StringComparison.Ordinal)
        && !returnUrl.Contains('\\', StringComparison.Ordinal)
        && !returnUrl.Any(char.IsControl);

    /// <summary><paramref name="returnUrl"/> when it may be followed, else <see langword="null"/>.</summary>
    public static string? Followable(string? returnUrl) => IsAuthorizeRequest(returnUrl) ? returnUrl : null;
}
