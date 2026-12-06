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

    /// <summary><c>Auth:RateLimits</c> (FR-477).</summary>
    public AuthRateLimitSettings RateLimits { get; init; } = new();
}

/// <summary>One certificate: <c>Pfx</c> (base64 PKCS#12) and its <c>Password</c>. Both are secrets (never logged).</summary>
public sealed class CertificateSetting
{
    public string? Pfx { get; set; }

    public string? Password { get; set; }
}

/// <summary>FR-477: the auth host's rate limits. The defaults are the spec's; tests raise the per-IP ones because every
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
}
