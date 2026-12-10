using Tevrin.Engine.Domain.Common;

namespace Tevrin.Platform.Domain.Access;

/// <summary>§4.111 check 1: the request's Bearer token.</summary>
public enum ConsumerTokenState
{
    /// <summary>No <c>Authorization: Bearer</c> header (a cookie, or nothing at all).</summary>
    Missing = 0,

    /// <summary>A token that isn't signed by the issuer, has expired, or is for another issuer or audience (a PAT too).</summary>
    Invalid = 1,

    /// <summary>A valid access token of the auth host for the consumer API.</summary>
    Valid = 2,
}

/// <summary>§4.111 check 2: the developer app the token's client belongs to.</summary>
public enum ConsumerAppState
{
    /// <summary>No app has the token's client id (deleted since the token was issued).</summary>
    Missing = 0,

    /// <summary>The app is disabled (FR-473).</summary>
    Disabled = 1,

    /// <summary>The app may call the API.</summary>
    Enabled = 2,
}

/// <summary>
/// What §4.111 decides one consumer API request on. <see cref="Slug"/> is the pack the route names, or the run's pack for
/// <c>/v1/runs/{runId}/…</c>; <c>null</c> for <c>GET /v1/workflows</c>, which needs only checks 1 and 2.
/// <see cref="RunInAppWorkspace"/> is set only on run routes (check 3): whether the run is in one of this app's workspaces.
/// <see cref="Access"/> is the app's grant for the pack (checks 4 and 6), read from the database at request time.
/// </summary>
public sealed record ConsumerRequestFacts(
    ConsumerTokenState Token,
    ConsumerAppState App,
    string? Slug = null,
    bool? RunInAppWorkspace = null,
    IReadOnlyCollection<string>? TokenScopes = null,
    AccessState? Grant = null,
    bool PackWithdrawn = false,
    bool OwnerSeesListing = false);

/// <summary>The decision: allowed, or the status, <c>errorCode</c> and <c>WWW-Authenticate</c> value of the refusal.</summary>
public sealed record ConsumerDecision(int Status, string? ErrorCode, string? WwwAuthenticate)
{
    public static ConsumerDecision Allowed { get; } = new(200, null, null);

    public bool IsAllowed => ErrorCode is null;
}

/// <summary>
/// FR-490, FR-495, §4.111 (1.0.0, M103): who may make a consumer API request, as one pure function. Checks run in order
/// and the first that fails decides: (1) a valid Bearer token, 401 <c>UNAUTHENTICATED</c>; (2) an existing, enabled app,
/// 403 <c>APP_DISABLED</c>; (3) on run routes, a run in one of the app's workspaces, 404; (4) a grant for the pack in any
/// state, 404 (an unknown or unseen pack looks the same); (5) the token's <c>pack:&lt;slug&gt;</c> scope, 403
/// <c>INSUFFICIENT_SCOPE</c>; (6) an active grant, a pack that isn't withdrawn and a listing the app's owner still sees
/// (D-1.0.0-62, <see cref="AppAccessRules.Consumer"/>), 403 <c>ACCESS_REVOKED</c>. Scope and grant are both needed, so
/// removing access takes effect on the next request rather than at token expiry.
/// </summary>
public static class ConsumerAuthorization
{
    /// <summary>The <c>WWW-Authenticate</c> of a request with no token at all (RFC 6750 §3.1: no error code).</summary>
    public const string BearerChallenge = "Bearer";

    /// <summary>The <c>WWW-Authenticate</c> of a token the API can't accept, or whose app can't use it.</summary>
    public const string InvalidTokenChallenge = "Bearer error=\"invalid_token\"";

    public static ConsumerDecision Decide(ConsumerRequestFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        // 1. The token.
        if (facts.Token != ConsumerTokenState.Valid)
        {
            return new ConsumerDecision(401, EngineErrorCodes.Unauthenticated, facts.Token == ConsumerTokenState.Missing ? BearerChallenge : InvalidTokenChallenge);
        }

        // 2. The app.
        if (facts.App != ConsumerAppState.Enabled)
        {
            return new ConsumerDecision(403, EngineErrorCodes.AppDisabled, InvalidTokenChallenge);
        }

        // 3. The run (run routes only). A run in none of the app's workspaces has no pack to name either.
        if (facts.RunInAppWorkspace == false)
        {
            return NotFound();
        }

        // GET /v1/workflows: checks 1 and 2 only.
        if (facts.Slug is not { } slug)
        {
            return ConsumerDecision.Allowed;
        }

        // 4. A grant, in any state; 6 is decided below, after the scope.
        var access = AppAccessRules.Consumer(facts.Grant, facts.PackWithdrawn, facts.OwnerSeesListing);
        if (access == ConsumerAccessDecision.NotFound)
        {
            return NotFound();
        }

        // 5. The scope.
        var scope = ScopeRequestRules.PackScope(slug);
        if (facts.TokenScopes is null || !facts.TokenScopes.Contains(scope, StringComparer.Ordinal))
        {
            return new ConsumerDecision(403, EngineErrorCodes.InsufficientScope, InsufficientScopeChallenge(scope));
        }

        // 6. The grant is active, the pack isn't withdrawn and the owner still sees the listing.
        return access == ConsumerAccessDecision.Allowed
            ? ConsumerDecision.Allowed
            : new ConsumerDecision(403, EngineErrorCodes.AccessRevoked, InsufficientScopeChallenge(scope));
    }

    /// <summary>RFC 6750 §3.1: <c>Bearer error="insufficient_scope", scope="pack:&lt;slug&gt;"</c>.</summary>
    public static string InsufficientScopeChallenge(string scope) => $"Bearer error=\"insufficient_scope\", scope=\"{scope}\"";

    private static ConsumerDecision NotFound() => new(404, EngineErrorCodes.NotFound, null);
}
