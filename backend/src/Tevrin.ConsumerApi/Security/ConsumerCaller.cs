using System.Security.Claims;
using OpenIddict.Abstractions;
using Tevrin.Platform.Consumer;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.ConsumerApi.Security;

/// <summary>
/// FR-490: who is calling, once §4.111 allowed the request: the app, and the pack the route names (by its slug, or the
/// run's pack), with the token's scopes. Set by <see cref="ConsumerAuthorizationFilter"/>; endpoints read it with
/// <see cref="ConsumerCallers.Caller"/>.
/// </summary>
public sealed record ConsumerCaller(ConsumerApp App, Guid? PackId, string? Slug);

/// <summary>Reading the caller and the token's claims.</summary>
public static class ConsumerCallers
{
    private const string Item = "tevrin.consumer.caller";

    /// <summary>The allowed caller of this request. Only endpoints behind <see cref="ConsumerAuthorizationFilter"/> have one.</summary>
    public static ConsumerCaller Caller(this HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Items[Item] as ConsumerCaller
            ?? throw new InvalidOperationException("The consumer API authorisation filter didn't run for this endpoint.");
    }

    internal static void SetCaller(this HttpContext http, ConsumerCaller caller) => http.Items[Item] = caller;

    /// <summary>The token's client id (<c>client_id</c>, else <c>sub</c>: the auth host sets both to the client).</summary>
    public static string? ClientId(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.GetClaim(Claims.ClientId) is { Length: > 0 } clientId ? clientId : principal.GetClaim(Claims.Subject);
    }

    /// <summary>The token's scopes: OpenIddict's mapped scopes, and the raw space-separated <c>scope</c> claim.</summary>
    public static IReadOnlySet<string> Scopes(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var scopes = new HashSet<string>(principal.GetScopes(), StringComparer.Ordinal);
        foreach (var claim in principal.FindAll(Claims.Scope))
        {
            scopes.UnionWith(claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        return scopes;
    }
}
