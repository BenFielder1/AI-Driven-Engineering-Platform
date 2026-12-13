namespace Tevrin.Auth.Configuration;

/// <summary>A setting that stops the auth host: the configuration <paramref name="Key"/> it names and why. Never holds a
/// configured value (certificates and passwords are secrets).</summary>
public sealed record AuthConfigurationProblem(string Key, string Message)
{
    /// <summary>The one log line the host writes before it exits (FR-469).</summary>
    public string LogLine => $"The auth host won't start: {Key} {Message}";
}

/// <summary>
/// FR-468, FR-469, FR-531 (pure): whether the auth host may start with its settings. The issuer and the consumer audience
/// are always required. Development and Testing (the E2E and integration-test modes) use ephemeral keys; any other
/// environment needs at least one signing and one encryption certificate, and the web client's secret and https redirect
/// URIs.
/// </summary>
public static class AuthConfigurationRules
{
    public const string IssuerKey = "Auth:Issuer";
    public const string ConsumerAudienceKey = "Auth:ConsumerAudience";
    public const string SigningCertificatesKey = "Auth:SigningCertificates";
    public const string EncryptionCertificatesKey = "Auth:EncryptionCertificates";
    public const string AllowLoopbackHttpKey = "Auth:AllowLoopbackHttp";
    public const string WebClientIdKey = "Auth:WebClient:ClientId";
    public const string WebClientSecretKey = "Auth:WebClient:ClientSecret";
    public const string WebClientRedirectUrisKey = "Auth:WebClient:RedirectUris";
    public const string WebClientPostLogoutRedirectUrisKey = "Auth:WebClient:PostLogoutRedirectUris";
    public const string PublicBaseUrlKey = "App:PublicBaseUrl";

    /// <summary>The prefix of every developer app's client id (<c>DeveloperAppRules.ClientIdPrefix</c>). The web client
    /// id may not start with it, so no app can ever take it (FR-531).</summary>
    public const string AppClientIdPrefix = Tevrin.Platform.Domain.Apps.DeveloperAppRules.ClientIdPrefix;

    /// <summary>Development (the dev loop and CI's E2E run) and Testing (integration tests) use ephemeral keys and may
    /// serve plain HTTP; every other environment is treated as production.</summary>
    public static bool IsEphemeralEnvironment(string environmentName) =>
        string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)
        || string.Equals(environmentName, "Testing", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// FR-469, FR-477: whether OpenIddict may serve plain HTTP. Development and Testing may; elsewhere only when
    /// <c>Auth:AllowLoopbackHttp</c> is set and the issuer is a loopback URL (<c>http://localhost:8081/</c>, the Docker
    /// Desktop cluster), which nothing outside the machine can reach. Any other issuer needs HTTPS (from the platform
    /// edge, through the forwarded headers).
    /// </summary>
    public static bool AllowsPlainHttp(AuthServerOptions options, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(options);
        return IsEphemeralEnvironment(environmentName)
            || (options.AllowLoopbackHttp && Uri.TryCreate(options.Issuer, UriKind.Absolute, out var issuer) && issuer.IsLoopback);
    }

    /// <summary>The problems that stop the host, in the order of the keys above; empty when it may start.
    /// <paramref name="app"/> (section <c>App</c>) is optional: only a malformed <c>App:PublicBaseUrl</c> is a problem.</summary>
    public static IReadOnlyList<AuthConfigurationProblem> Check(AuthServerOptions options, string environmentName, AuthAppOptions? app = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var ephemeral = IsEphemeralEnvironment(environmentName);
        var problems = new List<AuthConfigurationProblem>();

        var loopbackHttp = !ephemeral && options.AllowLoopbackHttp;
        if (UrlProblem(options.Issuer, requireHttps: !ephemeral, loopbackHttp) is { } issuer)
        {
            problems.Add(new(IssuerKey, issuer));
        }

        if (UrlProblem(options.ConsumerAudience, requireHttps: !ephemeral, loopbackHttp) is { } audience)
        {
            problems.Add(new(ConsumerAudienceKey, audience));
        }

        if (CertificatesProblem(options.SigningCertificates, ephemeral) is { } signing)
        {
            problems.Add(new(SigningCertificatesKey, signing));
        }

        if (CertificatesProblem(options.EncryptionCertificates, ephemeral) is { } encryption)
        {
            problems.Add(new(EncryptionCertificatesKey, encryption));
        }

        problems.AddRange(WebClientProblems(options.WebClient, ephemeral));
        if (!string.IsNullOrWhiteSpace(app?.PublicBaseUrl)
            && (!Uri.TryCreate(app.PublicBaseUrl, UriKind.Absolute, out var web) || (web.Scheme != Uri.UriSchemeHttps && web.Scheme != Uri.UriSchemeHttp)))
        {
            problems.Add(new(PublicBaseUrlKey, "must be an absolute http or https URL."));
        }

        return problems;
    }

    /// <summary>
    /// FR-531: the web client's settings. The client id is required and can't look like an app's. Outside Development and
    /// Testing the secret and at least one redirect URI are required. Every redirect and post-logout URI is absolute,
    /// without a fragment, and https, except a loopback host (<c>http://localhost:3000/…</c>, the dev loop and the
    /// Docker Desktop cluster), which may be http anywhere. Never echoes the secret.
    /// </summary>
    public static IEnumerable<AuthConfigurationProblem> WebClientProblems(WebClientSettings client, bool ephemeral)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (string.IsNullOrWhiteSpace(client.ClientId))
        {
            yield return new(WebClientIdKey, $"is required: set it to {WebClientSettings.DefaultClientId}.");
        }
        else if (client.ClientId.StartsWith(AppClientIdPrefix, StringComparison.OrdinalIgnoreCase))
        {
            yield return new(WebClientIdKey, $"must not start with {AppClientIdPrefix}, which developer apps use.");
        }

        if (!ephemeral && string.IsNullOrWhiteSpace(client.ClientSecret))
        {
            yield return new(WebClientSecretKey, "is required outside Development: set the web client's secret (the same value on api).");
        }

        if (!ephemeral && client.RedirectUris.Count == 0)
        {
            yield return new(WebClientRedirectUrisKey, "is required outside Development: set the web app's /api/auth/oidc/callback URL.");
        }

        if (client.RedirectUris.Select((uri, i) => (uri, i)).FirstOrDefault(e => RedirectUriProblem(e.uri) is not null) is { uri: not null } redirect)
        {
            yield return new($"{WebClientRedirectUrisKey}:{redirect.i}", RedirectUriProblem(redirect.uri)!);
        }

        if (client.PostLogoutRedirectUris.Select((uri, i) => (uri, i)).FirstOrDefault(e => RedirectUriProblem(e.uri) is not null) is { uri: not null } logout)
        {
            yield return new($"{WebClientPostLogoutRedirectUrisKey}:{logout.i}", RedirectUriProblem(logout.uri)!);
        }
    }

    /// <summary>FR-531 (pure): why <paramref name="value"/> can't be a web client redirect URI, or <see langword="null"/>.
    /// https, or http on a loopback host only.</summary>
    public static string? RedirectUriProblem(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return "must be an absolute URL.";
        }

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            return "must not have a fragment.";
        }

        if (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            return null;
        }

        return "must be an https URL (plain http only on a loopback host).";
    }

    private static string? UrlProblem(string? value, bool requireHttps, bool loopbackHttp)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "is required: set it to the public URL (https://…/).";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return "must be an absolute http or https URL.";
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return "must not have a query or a fragment.";
        }

        return requireHttps && uri.Scheme != Uri.UriSchemeHttps && !(loopbackHttp && uri.IsLoopback)
            ? "must be an https URL outside Development (plain http only on a loopback host with " + AllowLoopbackHttpKey + "=true)."
            : null;
    }

    private static string? CertificatesProblem(IList<CertificateSetting> certificates, bool ephemeral)
    {
        if (certificates.Count == 0)
        {
            return ephemeral ? null : "is required outside Development: set at least one certificate (Pfx in base64 and its Password).";
        }

        return certificates.Any(c => string.IsNullOrWhiteSpace(c.Pfx)) ? "has an entry with no Pfx." : null;
    }
}
