using System.Security.Cryptography.X509Certificates;

namespace Tevrin.Auth.Configuration;

/// <summary>
/// FR-468, FR-469: what the auth host starts with, decided before OpenIddict is configured: the issuer and the
/// certificates, or the problems that stop it. An empty certificate list means an ephemeral key, which
/// <see cref="AuthConfigurationRules"/> allows only in Development and Testing.
/// </summary>
public sealed class AuthStartup
{
    private AuthStartup(IReadOnlyList<AuthConfigurationProblem> problems, Uri? issuer, IReadOnlyList<X509Certificate2> signing, IReadOnlyList<X509Certificate2> encryption)
    {
        Problems = problems;
        Issuer = issuer;
        SigningCertificates = signing;
        EncryptionCertificates = encryption;
    }

    public IReadOnlyList<AuthConfigurationProblem> Problems { get; }

    /// <summary><c>Auth:Issuer</c>, when the host may start.</summary>
    public Uri? Issuer { get; }

    public IReadOnlyList<X509Certificate2> SigningCertificates { get; }

    public IReadOnlyList<X509Certificate2> EncryptionCertificates { get; }

    public bool CanStart => Problems.Count == 0;

    public static AuthStartup Prepare(AuthServerOptions options, string environmentName, AuthAppOptions? app = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var problems = AuthConfigurationRules.Check(options, environmentName, app);
        if (problems.Count > 0)
        {
            return new(problems, null, [], []);
        }

        var (signing, signingProblem) = AuthCertificates.Load(options.SigningCertificates, AuthConfigurationRules.SigningCertificatesKey);
        var (encryption, encryptionProblem) = AuthCertificates.Load(options.EncryptionCertificates, AuthConfigurationRules.EncryptionCertificatesKey);
        AuthConfigurationProblem[] loadProblems = [.. new[] { signingProblem, encryptionProblem }.OfType<AuthConfigurationProblem>()];
        return loadProblems.Length > 0
            ? new(loadProblems, null, [], [])
            : new([], new Uri(options.Issuer!, UriKind.Absolute), signing, encryption);
    }
}

/// <summary>FR-469: the start-up refusal line, <see cref="AuthConfigurationProblem.LogLine"/> as a structured log entry.</summary>
public static partial class AuthStartupLog
{
    /// <summary>The logger category of the refusal.</summary>
    public const string Category = "Tevrin.Auth.Configuration";

    [LoggerMessage(Level = LogLevel.Error, Message = "The auth host won't start: {Setting} {Reason}")]
    public static partial void Refused(ILogger logger, string setting, string reason);
}
