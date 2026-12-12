using Microsoft.AspNetCore.WebUtilities;
using Tevrin.Auth.Configuration;

namespace Tevrin.Auth.Server;

/// <summary>What happens to an authorization request (§4.123), before OpenIddict's own checks.</summary>
public enum AuthorizeOutcome
{
    /// <summary>The request may go on: OpenIddict validates it, then the authorize endpoint signs in or asks to.</summary>
    Continue,

    /// <summary>The Error page on <c>auth</c>; the browser is never sent to the request's <c>redirect_uri</c>.</summary>
    ErrorPage,

    /// <summary>A 302 to the (registered) <c>redirect_uri</c> with <c>error</c> and <c>state</c>.</summary>
    RedirectError,
}

/// <summary>The decision on one authorization request: <see cref="Error"/> is the OAuth error code (or the Error page's
/// reason, <see cref="AuthorizeRequestRules.ErrorPageReasons"/>).</summary>
public sealed record AuthorizeDecision(AuthorizeOutcome Outcome, string? Error = null, string? Description = null)
{
    public static AuthorizeDecision Continue { get; } = new(AuthorizeOutcome.Continue);
}

/// <summary>The parameters of an authorization request that <see cref="AuthorizeRequestRules"/> looks at.</summary>
public sealed record AuthorizeRequestFacts(
    string? ClientId,
    string? RedirectUri,
    string? ResponseType,
    string? ResponseMode,
    string? Scope,
    string? CodeChallenge,
    string? CodeChallengeMethod);

/// <summary>
/// FR-530, FR-531, §4.123 (pure): the authorize-request table. Only the web client may use the code flow:
/// <list type="bullet">
/// <item>a developer app's client id (<c>app_…</c>) gets <c>unauthorized_client</c> on the Error page (apps have no
/// registered redirect URIs, so there's nowhere safe to send it); an unknown client gets the Error page too;</item>
/// <item>a <c>redirect_uri</c> that isn't one of the web client's, matched exactly, gets the Error page
/// (<c>invalid_request</c>) and no redirect;</item>
/// <item>with a registered <c>redirect_uri</c>: anything but <c>response_type=code</c> gets
/// <c>unsupported_response_type</c>; a <c>response_mode</c> other than <c>query</c>, a missing <c>code_challenge</c>, or
/// a method other than <c>S256</c> (a missing method means <c>plain</c>, RFC 7636 §4.3) gets <c>invalid_request</c>; a
/// scope list without <c>openid</c> or with anything but <c>openid email profile</c> gets <c>invalid_scope</c>. Each is a
/// 302 to the <c>redirect_uri</c>.</item>
/// </list>
/// </summary>
public static class AuthorizeRequestRules
{
    public const string ResponseTypeCode = "code";
    public const string ResponseModeQuery = "query";
    public const string CodeChallengeMethodS256 = "S256";

    /// <summary>The scopes the web client may ask for; <c>openid</c> is required.</summary>
    public static readonly IReadOnlySet<string> AllowedScopes = new HashSet<string>(StringComparer.Ordinal) { "openid", "email", "profile" };

    /// <summary>The Error page's reasons (its <c>reason</c> query parameter).</summary>
    public static class ErrorPageReasons
    {
        public const string UnauthorizedClient = "unauthorized_client";
        public const string UnknownClient = "unknown_client";
        public const string InvalidRedirectUri = "invalid_redirect_uri";
    }

    public static AuthorizeDecision Evaluate(AuthorizeRequestFacts request, WebClientSettings client)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(client);

        if (string.IsNullOrEmpty(request.ClientId) || !string.Equals(request.ClientId, client.ClientId, StringComparison.Ordinal))
        {
            return request.ClientId is { } id && id.StartsWith(AuthConfigurationRules.AppClientIdPrefix, StringComparison.Ordinal)
                ? new(AuthorizeOutcome.ErrorPage, ErrorPageReasons.UnauthorizedClient, "Only Tevrin web can sign in here.")
                : new(AuthorizeOutcome.ErrorPage, ErrorPageReasons.UnknownClient, "The client isn't known.");
        }

        if (string.IsNullOrEmpty(request.RedirectUri) || !client.RedirectUris.Contains(request.RedirectUri, StringComparer.Ordinal))
        {
            return new(AuthorizeOutcome.ErrorPage, ErrorPageReasons.InvalidRedirectUri, "The redirect_uri isn't registered for this client.");
        }

        if (!string.Equals(request.ResponseType, ResponseTypeCode, StringComparison.Ordinal))
        {
            return new(AuthorizeOutcome.RedirectError, "unsupported_response_type", "Only response_type=code is supported.");
        }

        if (!string.IsNullOrEmpty(request.ResponseMode) && !string.Equals(request.ResponseMode, ResponseModeQuery, StringComparison.Ordinal))
        {
            return new(AuthorizeOutcome.RedirectError, "invalid_request", "Only response_mode=query is supported.");
        }

        if (string.IsNullOrEmpty(request.CodeChallenge))
        {
            return new(AuthorizeOutcome.RedirectError, "invalid_request", "The code_challenge parameter is required.");
        }

        if (!string.Equals(request.CodeChallengeMethod, CodeChallengeMethodS256, StringComparison.Ordinal))
        {
            return new(AuthorizeOutcome.RedirectError, "invalid_request", "The code_challenge_method must be S256.");
        }

        var scopes = (request.Scope ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!scopes.Contains("openid", StringComparer.Ordinal) || !scopes.All(AllowedScopes.Contains))
        {
            return new(AuthorizeOutcome.RedirectError, "invalid_scope", "The scope must include openid and only openid, email and profile.");
        }

        return AuthorizeDecision.Continue;
    }

    /// <summary>The 302 target of a <see cref="AuthorizeOutcome.RedirectError"/>: the registered
    /// <paramref name="redirectUri"/> with <c>error</c>, <c>error_description</c> and the request's <c>state</c>.</summary>
    public static string ErrorRedirect(string redirectUri, string error, string? description, string? state)
    {
        ArgumentNullException.ThrowIfNull(redirectUri);
        var parameters = new Dictionary<string, string?> { ["error"] = error };
        if (!string.IsNullOrEmpty(description))
        {
            parameters["error_description"] = description;
        }

        if (!string.IsNullOrEmpty(state))
        {
            parameters["state"] = state;
        }

        return QueryHelpers.AddQueryString(redirectUri, parameters);
    }
}
