using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Apps;

/// <summary>
/// FR-475 (1.0.0): initial access tokens for dynamic client registration (FR-474). The plain token is
/// <c>tevrin_iat_</c> + base64url(32 random bytes), shown once; only the SHA-256 hash (lowercase hex) of the whole token
/// is stored. A token is valid for one hour and one registration, and a user holds at most five live ones.
/// </summary>
public static class InitialAccessTokenRules
{
    public const string Prefix = "tevrin_iat_";

    public const int SecretBytes = 32;

    /// <summary>FR-475: a user has at most 5 unexpired tokens.</summary>
    public const int MaxUnexpiredPerUser = 5;

    /// <summary>The limit <c>LIMIT_EXCEEDED</c> names in <c>reason</c>.</summary>
    public const string Limit = "initialAccessTokens";

    /// <summary>FR-475: valid for 1 hour.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    // base64url of 32 bytes without padding is 43 characters.
    private const int EncodedSecretLength = 43;

    private static readonly SearchValues<char> Base64UrlAlphabet =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    /// <summary>Builds the plain token from <see cref="SecretBytes"/> random bytes (randomness is the caller's seam).</summary>
    public static string Format(ReadOnlySpan<byte> secret)
    {
        if (secret.Length != SecretBytes)
        {
            throw new ArgumentException($"A token secret is {SecretBytes} bytes.", nameof(secret));
        }

        return Prefix + Base64Url.EncodeToString(secret);
    }

    /// <summary>Cheap shape check before any database lookup: <see cref="Prefix"/>, then 43 base64url characters.</summary>
    public static bool IsWellFormed(string? token) =>
        token is not null
        && token.Length == Prefix.Length + EncodedSecretLength
        && token.StartsWith(Prefix, StringComparison.Ordinal)
        && !token.AsSpan(Prefix.Length).ContainsAnyExcept(Base64UrlAlphabet);

    /// <summary>The stored form: SHA-256 of the UTF-8 token, lowercase hex (64 characters).</summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }

    /// <summary>When a token created at <paramref name="now"/> expires.</summary>
    public static DateTimeOffset ExpiresAt(DateTimeOffset now) => now + Lifetime;

    /// <summary>FR-475: a token registers a client only while it is unused and unexpired.</summary>
    public static bool IsUsable(DateTimeOffset expiresAt, DateTimeOffset? usedAt, DateTimeOffset now) =>
        usedAt is null && expiresAt > now;

    /// <summary>
    /// FR-475: <c>null</c> when a user holding <paramref name="liveCount"/> usable tokens may create one more, else 409
    /// <c>LIMIT_EXCEEDED</c>. A used token can't register again, so it no longer counts against the five.
    /// </summary>
    public static DomainError? CheckAdd(int liveCount) =>
        liveCount < MaxUnexpiredPerUser
            ? null
            : new DomainError(ErrorCodes.LimitExceeded, $"You can have at most {MaxUnexpiredPerUser} unexpired initial access tokens.") { Reason = Limit };

    /// <summary>The token of an <c>Authorization: Bearer …</c> header, or <c>null</c> when there is none.</summary>
    public static string? FromAuthorization(string? authorization)
    {
        const string bearer = "Bearer ";
        if (authorization is null || !authorization.StartsWith(bearer, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = authorization[bearer.Length..].Trim();
        return token.Length == 0 ? null : token;
    }
}
