namespace Tevrin.Auth.Configuration;

/// <summary>FR-468, FR-469, FR-477, SPEC §9.5: the auth host's settings (section <c>Auth</c>). Read once at start-up, before
/// OpenIddict is configured; <see cref="AuthConfigurationRules"/> decides whether the host may start with them.</summary>
public sealed class AuthServerOptions
{
    public const string SectionName = "Auth";

    /// <summary><c>Auth:Issuer</c>: the public URL of the auth host (<c>https://auth.tevrin.dev/</c>). Required, never
    /// inferred from the request (FR-468).</summary>
    public string? Issuer { get; set; }

    /// <summary><c>Auth:ConsumerAudience</c>: the consumer API's resource, the access tokens' <c>aud</c> (FR-469).</summary>
    public string? ConsumerAudience { get; set; }

    /// <summary><c>Auth:AllowLoopbackHttp</c> (default <see langword="false"/>): outside Development and Testing, accept a
    /// plain-http issuer and audience on a loopback host (<c>http://localhost:8081/</c>, the Docker Desktop cluster) and
    /// serve OpenIddict over HTTP. Opt-in; a non-loopback http URL is refused either way.</summary>
    public bool AllowLoopbackHttp { get; set; }

    /// <summary><c>Auth:SigningCertificates[]</c>: RSA certificates (PFX in base64 with a password) that sign access
    /// tokens. Several may be listed for rotation (SPEC §8.1).</summary>
    public IList<CertificateSetting> SigningCertificates { get; init; } = [];

    /// <summary><c>Auth:EncryptionCertificates[]</c>: RSA certificates for the tokens OpenIddict encrypts (access tokens
    /// are signed only, D-1.0.0-19).</summary>
    public IList<CertificateSetting> EncryptionCertificates { get; init; } = [];

    /// <summary><c>Auth:RateLimits</c> (FR-477, FR-533).</summary>
    public AuthRateLimitSettings RateLimits { get; init; } = new();

    /// <summary><c>Auth:WebClient</c> (FR-531): the one client of the authorization code flow, Tevrin web.</summary>
    public WebClientSettings WebClient { get; init; } = new();
}

/// <summary>
/// FR-531 (1.0.0): the <c>tevrin-web</c> client, synced into OpenIddict at start-up (<see cref="Server.WebClientSync"/>).
/// Confidential, implicit consent, PKCE required, the code flow only. Redirect URIs match exactly.
/// </summary>
public sealed class WebClientSettings
{
    /// <summary>The default client id; reserved, no developer app or registration can take it.</summary>
    public const string DefaultClientId = "tevrin-web";

    /// <summary><c>Auth:WebClient:ClientId</c> (default <see cref="DefaultClientId"/>).</summary>
    public string ClientId { get; set; } = DefaultClientId;

    /// <summary><c>Auth:WebClient:ClientSecret</c>: shared with <c>api</c>; a secret, never logged. Required outside
    /// Development and Testing; without it there the client isn't synced.</summary>
    public string? ClientSecret { get; set; }

    /// <summary><c>Auth:WebClient:RedirectUris[]</c>: <c>{App:PublicBaseUrl}/api/auth/oidc/callback</c> per environment.</summary>
    public IList<string> RedirectUris { get; init; } = [];

    /// <summary><c>Auth:WebClient:PostLogoutRedirectUris[]</c>: where <c>/connect/endsession</c> may send the browser.</summary>
    public IList<string> PostLogoutRedirectUris { get; init; } = [];
}

/// <summary>FR-532 (1.0.0): the web app's address (section <c>App</c>), which the sign-in pages link to.</summary>
public sealed class AuthAppOptions
{
    public const string SectionName = "App";

    /// <summary><c>App:PublicBaseUrl</c>: the web app (<c>https://www.tevrin.dev</c>). When it isn't set, the origin of
    /// the first web client redirect URI is used.</summary>
    public string? PublicBaseUrl { get; set; }
}

/// <summary>One certificate: <c>Pfx</c> (base64 PKCS#12) and its <c>Password</c>. Both are secrets (never logged).</summary>
public sealed class CertificateSetting
{
    public string? Pfx { get; set; }

    public string? Password { get; set; }
}

/// <summary>FR-477, FR-533: the auth host's rate limits. The defaults are the spec's; tests raise the per-IP ones because every
/// test request comes from one address.</summary>
public sealed class AuthRateLimitSettings
{
    /// <summary><c>/connect/token</c> requests per client IP per minute.</summary>
    public int TokenPerIpPerMinute { get; set; } = 30;

    /// <summary><c>/connect/token</c> requests per client id per minute.</summary>
    public int TokenPerClientPerMinute { get; set; } = 30;

    /// <summary><c>/connect/register</c> requests per client IP per hour.</summary>
    public int RegisterPerIpPerHour { get; set; } = 10;

    /// <summary><c>/connect/register</c> requests per initial access token per hour.</summary>
    public int RegisterPerTokenPerHour { get; set; } = 10;

    /// <summary>FR-533: password sign-ins (<c>POST /account/signin</c>) per client IP per minute.</summary>
    public int SignInPerIpPerMinute { get; set; } = 5;

    /// <summary>FR-533: account registrations (<c>POST /account/register</c>) per client IP per minute.</summary>
    public int AccountRegisterPerIpPerMinute { get; set; } = 5;

    /// <summary>FR-531: <c>/connect/token</c> requests per client IP per minute that name the web client. Every code
    /// exchange comes from <c>api</c>'s address, so the developer apps' per-IP and per-client limits would cap sign-ins
    /// for everyone; the web client gets its own, larger bucket instead.</summary>
    public int WebTokenPerIpPerMinute { get; set; } = 600;

    /// <summary>FR-537, §4.125: unknown sign-in tickets at <c>/account/external</c> per client IP per minute; past it the
    /// page answers 429.</summary>
    public int UnknownTicketPerIpPerMinute { get; set; } = Tevrin.Platform.Domain.Accounts.SignInTicketRules.UnknownTicketsPerIpPerMinute;
}
