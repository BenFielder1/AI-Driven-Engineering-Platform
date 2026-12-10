using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Platform.Domain.Accounts;

/// <summary>How an account's email became verified (the <c>EMAIL_VERIFIED</c> event's <c>method</c>).</summary>
public static class EmailVerificationMethods
{
    /// <summary>The account confirmed a link sent by <c>POST /api/auth/verify-email</c>.</summary>
    public const string Link = "link";

    /// <summary>An admin marked it verified.</summary>
    public const string Admin = "admin";
}

/// <summary>
/// FR-483 (1.0.0, M101): verification links. The plain token is base64url(32 random bytes), sent once in the email and
/// never stored; only its SHA-256 hash (lowercase hex) is. A link is valid for 24 hours and confirms once, and only the
/// address it was sent to: if the account's email changed since, the link has expired. Unknown tokens are 404
/// <c>NOT_FOUND</c>; a used one 410 <c>LINK_USED</c>; an expired one 410 <c>LINK_EXPIRED</c>.
/// </summary>
public static class EmailVerificationRules
{
    public const int SecretBytes = 32;

    /// <summary>The error codes (declared in the host's error table as <c>LINK_EXPIRED</c> and <c>LINK_USED</c>).</summary>
    public const string LinkExpired = "LINK_EXPIRED";

    public const string LinkUsed = "LINK_USED";

    /// <summary>FR-483: a link is valid for 24 hours.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    // base64url of 32 bytes without padding is 43 characters.
    private const int EncodedLength = 43;

    private static readonly SearchValues<char> Base64UrlAlphabet =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    /// <summary>The plain token from <see cref="SecretBytes"/> random bytes (randomness is the caller's seam).</summary>
    public static string Format(ReadOnlySpan<byte> secret)
    {
        if (secret.Length != SecretBytes)
        {
            throw new ArgumentException($"A token secret is {SecretBytes} bytes.", nameof(secret));
        }

        return Base64Url.EncodeToString(secret);
    }

    /// <summary>Cheap shape check before any database lookup: 43 base64url characters.</summary>
    public static bool IsWellFormed(string? token) =>
        token is { Length: EncodedLength } && !token.AsSpan().ContainsAnyExcept(Base64UrlAlphabet);

    /// <summary>The stored form: SHA-256 of the UTF-8 token, lowercase hex (64 characters).</summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    /// <summary>When a link created at <paramref name="now"/> expires.</summary>
    public static DateTimeOffset ExpiresAt(DateTimeOffset now) => now + Lifetime;

    /// <summary>
    /// FR-483: <c>null</c> when a found link may confirm now, else the refusal: 410 <c>LINK_USED</c> when it was used,
    /// 410 <c>LINK_EXPIRED</c> when it expired or the account's email is no longer the address it was sent to.
    /// </summary>
    public static DomainError? Check(DateTimeOffset expiresAt, DateTimeOffset? usedAt, string linkEmail, string? accountEmail, DateTimeOffset now)
    {
        if (usedAt is not null)
        {
            return new DomainError(LinkUsed, "This verification link has already been used.");
        }

        var sameAddress = string.Equals(linkEmail?.Trim(), accountEmail?.Trim(), StringComparison.OrdinalIgnoreCase);
        return expiresAt <= now || !sameAddress
            ? new DomainError(LinkExpired, "This verification link has expired. Ask for a new one from your account page.")
            : null;
    }
}
