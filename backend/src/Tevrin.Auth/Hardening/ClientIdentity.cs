using System.Net.Http.Headers;
using System.Text;

namespace Tevrin.Auth.Hardening;

/// <summary>
/// FR-477 (pure): the client a token request claims to be, for the per-client rate limit. Read from HTTP Basic
/// credentials (<c>client_secret_basic</c>, RFC 6749 §2.3.1: form-encoded, then base64) or the form's <c>client_id</c>
/// (<c>client_secret_post</c>). Only the id is read; the secret is never kept. Unauthenticated: OpenIddict checks it.
/// </summary>
public static class ClientIdentity
{
    /// <summary>Longest client id used as a partition key or written to the audit log.</summary>
    public const int MaxLength = 100;

    /// <summary>The claimed client id, or <see langword="null"/> when the request names none.</summary>
    public static string? FromRequest(string? authorizationHeader, string? formClientId)
    {
        if (AuthenticationHeaderValue.TryParse(authorizationHeader, out var header)
            && string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
            && header.Parameter is { Length: > 0 } parameter)
        {
            return FromBasic(parameter);
        }

        return Bound(formClientId);
    }

    /// <summary><paramref name="clientId"/> trimmed to <see cref="MaxLength"/>, or <see langword="null"/> when empty.</summary>
    public static string? Bound(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? null : clientId.Length <= MaxLength ? clientId : clientId[..MaxLength];

    private static string? FromBasic(string parameter)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(parameter);
        }
        catch (FormatException)
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(bytes);
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        return colon <= 0 ? null : Bound(Uri.UnescapeDataString(text[..colon].Replace('+', ' ')));
    }
}
