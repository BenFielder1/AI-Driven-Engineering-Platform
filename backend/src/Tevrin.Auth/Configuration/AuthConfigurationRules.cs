namespace Tevrin.Auth.Configuration;

/// <summary>A setting that stops the auth host: the configuration <paramref name="Key"/> it names and why. Never holds a
/// configured value (certificates and passwords are secrets).</summary>
public sealed record AuthConfigurationProblem(string Key, string Message)
{
    /// <summary>The one log line the host writes before it exits (FR-469).</summary>
    public string LogLine => $"The auth host won't start: {Key} {Message}";
}

/// <summary>
/// FR-468, FR-469 (pure): whether the auth host may start with its settings. The issuer and the consumer audience are
/// always required. Development and Testing (the E2E and integration-test modes) use ephemeral keys; any other
/// environment needs at least one signing and one encryption certificate.
/// </summary>
public static class AuthConfigurationRules
{
    public const string IssuerKey = "Auth:Issuer";
    public const string ConsumerAudienceKey = "Auth:ConsumerAudience";
    public const string SigningCertificatesKey = "Auth:SigningCertificates";
    public const string EncryptionCertificatesKey = "Auth:EncryptionCertificates";
    public const string AllowLoopbackHttpKey = "Auth:AllowLoopbackHttp";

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

    /// <summary>The problems that stop the host, in the order of the keys above; empty when it may start.</summary>
    public static IReadOnlyList<AuthConfigurationProblem> Check(AuthServerOptions options, string environmentName)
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

        return problems;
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
