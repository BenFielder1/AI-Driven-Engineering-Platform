using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Tevrin.Platform.Domain.Accounts;

/// <summary>The <c>purpose</c> of a sign-in ticket (§4.125, §5 <c>sign_in_tickets</c>).</summary>
public static class SignInTicketPurposes
{
    /// <summary>A Git-host sign-in of a matched or new account: redeeming it signs in.</summary>
    public const string SignIn = "sign_in";

    /// <summary>The Git-host email matches an existing account that isn't linked yet: redeeming it asks for that
    /// account's password first.</summary>
    public const string Link = "link";
}

/// <summary>What redeeming a ticket at <c>GET /account/external</c> (or posting its Link form) gives (§4.125).</summary>
public enum SignInTicketOutcome
{
    /// <summary><c>sign_in</c>, unused, not expired, binding matches: use it, set <c>tevrin.idp</c>, go to <c>return_url</c>.</summary>
    SignIn,

    /// <summary><c>link</c>, unused, not expired, binding matches: show "Link &lt;host&gt; to your account".</summary>
    ShowLinkPage,

    /// <summary>Already used: "This sign-in link has already been used. Sign in again."</summary>
    AlreadyUsed,

    /// <summary>Expired: "This sign-in link has expired. Sign in again."</summary>
    Expired,

    /// <summary>Valid, but the binding cookie is missing or different: the ticket is burned (used); "We couldn't finish
    /// signing you in. Sign in again."</summary>
    BindingMismatch,

    /// <summary>No such ticket: the same error as a mismatch, and the attempt counts toward the per-IP limit.</summary>
    Unknown,

    /// <summary><c>link</c> with the right password: the login is added, the ticket confirmed, <c>tevrin.idp</c> set.</summary>
    Linked,

    /// <summary><c>link</c> with a wrong password, fewer than <see cref="SignInTicketRules.MaxLinkPasswordAttempts"/> so far.</summary>
    WrongPassword,

    /// <summary><c>link</c> with the <see cref="SignInTicketRules.MaxLinkPasswordAttempts"/>th wrong password: the ticket is
    /// used; Error.</summary>
    TooManyPasswords,
}

/// <summary>A stored ticket as the rules see it.</summary>
public sealed record SignInTicketState(string Purpose, string BindingHash, DateTimeOffset ExpiresAt, DateTimeOffset? UsedAt)
{
    public bool IsLink => Purpose == SignInTicketPurposes.Link;
}

/// <summary>
/// FR-537, §4.125, D-1.0.0-74 (pure): sign-in tickets hand a Git-host sign-in done in <c>api</c> to <c>auth</c>. A ticket is
/// base64url(32 random bytes) made by <c>api</c> and stored only as its SHA-256 hash (lowercase hex). It lasts
/// <see cref="Lifetime"/> (60 s), is used once, and is bound to the browser that started the sign-in: <c>auth</c> sets
/// <see cref="BindingCookieName"/> (a random value) and passes SHA-256 of it as <c>idpBinding</c>; at redemption the hash of
/// the cookie must equal the ticket's <c>binding_hash</c>, so a ticket made in another browser can't sign this one in
/// (login CSRF). A <c>link</c> ticket allows <see cref="MaxLinkPasswordAttempts"/> wrong passwords.
/// </summary>
public static class SignInTicketRules
{
    /// <summary>The ticket's random bytes.</summary>
    public const int SecretBytes = 32;

    /// <summary>§4.125: a ticket expires 60 seconds after it is made.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>§4.125: the binding cookie on <c>auth</c>: random, HttpOnly, SameSite=Lax, path <c>/account</c>, 10 minutes.</summary>
    public const string BindingCookieName = "tevrin.idp.bind";

    public const string BindingCookiePath = "/account";

    public static readonly TimeSpan BindingLifetime = TimeSpan.FromMinutes(10);

    /// <summary>§4.125: the third wrong password on the Link page burns the ticket.</summary>
    public const int MaxLinkPasswordAttempts = 3;

    /// <summary>§4.125: unknown tickets a client IP may try in a minute.</summary>
    public const int UnknownTicketsPerIpPerMinute = 10;

    /// <summary>Tickets older than this are deleted by <c>auth</c>'s daily pruning.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(1);

    /// <summary>The <c>idp</c> values of the Git hosts (FR-530).</summary>
    public const string GitHubIdp = "github";

    public const string GitLabIdpPrefix = "gitlab:";

    public const string BitbucketIdp = "bitbucket";

    /// <summary>The longest <c>return_url</c> kept (an authorization request with PKCE, state and nonce is well under it).</summary>
    public const int MaxReturnUrlLength = 4096;

    /// <summary>The only return URLs <c>auth</c> follows start with this (FR-532, §4.123).</summary>
    public const string AuthorizePrefix = "/connect/authorize?";

    // base64url of 32 bytes without padding is 43 characters.
    private const int EncodedLength = 43;

    private static readonly SearchValues<char> Base64UrlAlphabet =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    private static readonly SearchValues<char> LowerHex = SearchValues.Create("0123456789abcdef");

    /// <summary>The plain ticket (or binding value) from <see cref="SecretBytes"/> random bytes (randomness is the caller's
    /// seam).</summary>
    public static string Format(ReadOnlySpan<byte> secret)
    {
        if (secret.Length != SecretBytes)
        {
            throw new ArgumentException($"A ticket secret is {SecretBytes} bytes.", nameof(secret));
        }

        return Base64Url.EncodeToString(secret);
    }

    /// <summary>Cheap shape check before any database lookup: 43 base64url characters.</summary>
    public static bool IsWellFormed(string? ticket) =>
        ticket is { Length: EncodedLength } && !ticket.AsSpan().ContainsAnyExcept(Base64UrlAlphabet);

    /// <summary>The stored form of a ticket, and the <c>idpBinding</c> of a binding value: SHA-256 of the UTF-8 text,
    /// lowercase hex (64 characters).</summary>
    public static string Hash(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    /// <summary>An <c>idpBinding</c> as <c>api</c> accepts it: 64 lowercase hex characters.</summary>
    public static bool IsBindingHash(string? value) =>
        value is { Length: 64 } && !value.AsSpan().ContainsAnyExcept(LowerHex);

    /// <summary>When a ticket made at <paramref name="now"/> expires.</summary>
    public static DateTimeOffset ExpiresAt(DateTimeOffset now) => now + Lifetime;

    /// <summary>Whether the binding cookie's value hashes to the ticket's <paramref name="bindingHash"/> (constant time).</summary>
    public static bool BindingMatches(string? bindingCookie, string bindingHash)
    {
        ArgumentNullException.ThrowIfNull(bindingHash);
        if (string.IsNullOrEmpty(bindingCookie) || bindingCookie.Length > 200 || !IsBindingHash(bindingHash))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(bindingCookie)), Encoding.ASCII.GetBytes(bindingHash));
    }

    /// <summary>
    /// §4.125, redemption: the outcome for <paramref name="ticket"/> (null when unknown) and the browser's binding cookie at
    /// <paramref name="now"/>. Checked in order: unknown, used, expired, binding, then purpose.
    /// </summary>
    public static SignInTicketOutcome Redeem(SignInTicketState? ticket, string? bindingCookie, DateTimeOffset now)
    {
        if (ticket is null)
        {
            return SignInTicketOutcome.Unknown;
        }

        if (ticket.UsedAt is not null)
        {
            return SignInTicketOutcome.AlreadyUsed;
        }

        if (ticket.ExpiresAt <= now)
        {
            return SignInTicketOutcome.Expired;
        }

        if (!BindingMatches(bindingCookie, ticket.BindingHash))
        {
            return SignInTicketOutcome.BindingMismatch;
        }

        return ticket.IsLink ? SignInTicketOutcome.ShowLinkPage : SignInTicketOutcome.SignIn;
    }

    /// <summary>
    /// §4.125, the Link form: the ticket must still redeem to <see cref="SignInTicketOutcome.ShowLinkPage"/>; then the right
    /// password links, and a wrong one is <see cref="SignInTicketOutcome.WrongPassword"/> until the
    /// <see cref="MaxLinkPasswordAttempts"/>th (<paramref name="failedSoFar"/> counts the earlier ones), which burns it.
    /// </summary>
    public static SignInTicketOutcome LinkPassword(SignInTicketState? ticket, string? bindingCookie, DateTimeOffset now, bool passwordRight, int failedSoFar)
    {
        var redeemed = Redeem(ticket, bindingCookie, now);
        if (redeemed != SignInTicketOutcome.ShowLinkPage)
        {
            return redeemed == SignInTicketOutcome.SignIn ? SignInTicketOutcome.BindingMismatch : redeemed;
        }

        if (passwordRight)
        {
            return SignInTicketOutcome.Linked;
        }

        return failedSoFar + 1 >= MaxLinkPasswordAttempts ? SignInTicketOutcome.TooManyPasswords : SignInTicketOutcome.WrongPassword;
    }

    /// <summary>§4.125 row 8: the outcome of a wrong password once it is counted (<paramref name="attemptsAfter"/>, or
    /// <see langword="null"/> when the ticket was already used by another request).</summary>
    public static SignInTicketOutcome WrongPasswordCounted(int? attemptsAfter) => attemptsAfter switch
    {
        null => SignInTicketOutcome.AlreadyUsed,
        >= MaxLinkPasswordAttempts => SignInTicketOutcome.TooManyPasswords,
        _ => SignInTicketOutcome.WrongPassword,
    };

    /// <summary>Whether the outcome uses up (burns) the ticket.</summary>
    public static bool Burns(SignInTicketOutcome outcome) =>
        outcome is SignInTicketOutcome.SignIn or SignInTicketOutcome.BindingMismatch or SignInTicketOutcome.Linked or SignInTicketOutcome.TooManyPasswords;

    /// <summary>The §7.2 sentence of an error outcome, else <see langword="null"/>.</summary>
    public static string? ErrorMessage(SignInTicketOutcome outcome) => outcome switch
    {
        SignInTicketOutcome.AlreadyUsed => "This sign-in link has already been used. Sign in again.",
        SignInTicketOutcome.Expired => "This sign-in link has expired. Sign in again.",
        SignInTicketOutcome.BindingMismatch or SignInTicketOutcome.Unknown or SignInTicketOutcome.TooManyPasswords
            => "We couldn't finish signing you in. Sign in again.",
        _ => null,
    };

    /// <summary>The §7.2 copy of a wrong password on the Link page.</summary>
    public const string WrongPasswordMessage = "That password isn't right.";

    /// <summary>
    /// §4.125, link completion on <c>api</c>: only a confirmed, unexpired <c>link</c> ticket of the same user as the
    /// pending external cookie, for the same Git-host identity.
    /// </summary>
    public static bool CanCompleteLink(
        string purpose, DateTimeOffset? confirmedAt, DateTimeOffset expiresAt, Guid ticketUserId, string? ticketProviderKey,
        Guid? pendingUserId, string? pendingProviderKey, DateTimeOffset now) =>
        purpose == SignInTicketPurposes.Link
        && confirmedAt is not null
        && expiresAt > now
        && pendingUserId == ticketUserId
        && !string.IsNullOrEmpty(ticketProviderKey)
        && string.Equals(ticketProviderKey, pendingProviderKey, StringComparison.Ordinal);

    /// <summary>FR-530: the <c>idp</c> of a GitLab instance.</summary>
    public static string GitLabIdp(Guid instanceId) => GitLabIdpPrefix + instanceId.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>The Git host (<c>github</c>, <c>gitlab</c> or <c>bitbucket</c>, as in <c>/api/auth/{host}/…</c>) of an
    /// <c>idp</c>, else <see langword="null"/>.</summary>
    public static string? HostOf(string? idp) => idp switch
    {
        GitHubIdp => "github",
        BitbucketIdp => "bitbucket",
        _ when GitLabInstanceOf(idp) is not null => "gitlab",
        _ => null,
    };

    /// <summary>The GitLab instance of a <c>gitlab:&lt;instanceId&gt;</c> idp, else <see langword="null"/>.</summary>
    public static Guid? GitLabInstanceOf(string? idp) =>
        idp is not null && idp.StartsWith(GitLabIdpPrefix, StringComparison.Ordinal)
        && Guid.TryParseExact(idp[GitLabIdpPrefix.Length..], "D", out var id)
            ? id
            : null;

    /// <summary>FR-532, §4.123: a return URL <c>auth</c> follows: a local <c>/connect/authorize?…</c> URL with no backslash or
    /// control character, at most <see cref="MaxReturnUrlLength"/> long.</summary>
    public static bool IsAuthorizeReturnUrl(string? returnUrl) =>
        returnUrl is { Length: > 0 and <= MaxReturnUrlLength }
        && returnUrl.StartsWith(AuthorizePrefix, StringComparison.Ordinal)
        && !returnUrl.Contains('\\', StringComparison.Ordinal)
        && !returnUrl.Any(char.IsControl);

    /// <summary>FR-588 (1.1.0): <c>auth</c>'s Change password page, where a sign-in that is too old (<see cref="PasswordChangeRules"/>)
    /// returns after signing in again.</summary>
    public const string AccountPasswordPath = "/account/password";

    /// <summary>FR-532, FR-588: a return URL <c>auth</c>'s pages follow and a ticket keeps: an authorization request
    /// (<see cref="IsAuthorizeReturnUrl"/>), or exactly <see cref="AccountPasswordPath"/>.</summary>
    public static bool IsReturnUrl(string? returnUrl) =>
        IsAuthorizeReturnUrl(returnUrl) || string.Equals(returnUrl, AccountPasswordPath, StringComparison.Ordinal);
}

/// <summary>
/// FR-536, FR-537 (pure): the addresses on <c>auth</c> that <c>api</c> sends the browser to, built from <c>Auth:Issuer</c>
/// (never from a request).
/// </summary>
public static class WebSignInUrls
{
    /// <summary>The path of <c>auth</c>'s ticket redemption page.</summary>
    public const string AccountExternalPath = "account/external";

    /// <summary>The path of <c>auth</c>'s end-session endpoint.</summary>
    public const string EndSessionPath = "connect/endsession";

    /// <summary>FR-535: the discovery document's path under the issuer (kept here: FR-502, api names no auth route).</summary>
    public const string DiscoveryPath = ".well-known/openid-configuration";

    /// <summary>§4.125 step 3: <c>{issuer}account/external?ticket=…</c>.</summary>
    public static string AccountExternal(Uri issuer, string ticket)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(ticket);
        return Base(issuer) + AccountExternalPath + "?ticket=" + Uri.EscapeDataString(ticket);
    }

    /// <summary>FR-536: <c>{issuer}connect/endsession?client_id=…&amp;post_logout_redirect_uri=…</c>.</summary>
    public static string EndSession(Uri issuer, string clientId, string postLogoutRedirectUri)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(clientId);
        ArgumentNullException.ThrowIfNull(postLogoutRedirectUri);
        return Base(issuer) + EndSessionPath
            + "?client_id=" + Uri.EscapeDataString(clientId)
            + "&post_logout_redirect_uri=" + Uri.EscapeDataString(postLogoutRedirectUri);
    }

    /// <summary>
    /// FR-537 link completion: where the browser continues, the ticket's interrupted authorization request on the issuer
    /// (<c>{issuer}connect/authorize?…</c>) or, FR-588, its Change password page, or <see langword="null"/> when the ticket
    /// kept none.
    /// </summary>
    public static string? AuthorizeContinuation(Uri issuer, string? ticketReturnUrl)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        return SignInTicketRules.IsReturnUrl(ticketReturnUrl) ? Base(issuer) + ticketReturnUrl![1..] : null;
    }

    /// <summary>FR-588 (1.1.0): <c>{issuer}account/password</c>, the page where a password is changed or first set, so no
    /// password reaches the web domain (D-1.1.0-21).</summary>
    public static string AccountPassword(Uri issuer)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        return Base(issuer) + SignInTicketRules.AccountPasswordPath[1..];
    }

    /// <summary>FR-536: the web app's home, <c>{App:PublicBaseUrl}/</c>.</summary>
    public static string WebHome(string publicBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(publicBaseUrl);
        return publicBaseUrl.TrimEnd('/') + "/";
    }

    private static string Base(Uri issuer) => issuer.AbsoluteUri.TrimEnd('/') + "/";
}
