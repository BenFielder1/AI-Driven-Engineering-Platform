using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Tevrin.Auth.Configuration;
using Tevrin.Auth.Pruning;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-468, FR-469, FR-471: whether the auth host may start with its settings, how it reads its certificates,
/// and the pruning threshold.</summary>
public class AuthConfigurationRulesTests
{
    private const string Password = "test-password";

    private static AuthServerOptions Valid(params CertificateSetting[] certificates) => new()
    {
        Issuer = "https://auth.tevrin.test/",
        ConsumerAudience = "https://api.tevrin.test/",
        SigningCertificates = [.. certificates],
        EncryptionCertificates = [.. certificates],
        // FR-531: a production web client (the secret and an https redirect URI).
        WebClient = new WebClientSettings
        {
            ClientSecret = "web-client-secret",
            RedirectUris = ["https://web.tevrin.test/api/auth/oidc/callback"],
        },
    };

    private static CertificateSetting Certificate(bool rsa = true)
    {
        using var key = rsa ? (AsymmetricAlgorithm)RSA.Create(2048) : ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = key is RSA r
            ? new CertificateRequest("CN=Tevrin test", r, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : new CertificateRequest("CN=Tevrin test", (ECDsa)key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return new CertificateSetting { Pfx = Convert.ToBase64String(certificate.Export(X509ContentType.Pkcs12, Password)), Password = Password };
    }

    [Fact]
    public void FR469_production_without_certificates_names_Auth_SigningCertificates_once()
    {
        var problems = AuthConfigurationRules.Check(Valid(), "Production");

        Assert.Single(problems, p => p.LogLine.Contains("Auth:SigningCertificates", StringComparison.Ordinal));
        Assert.Equal(["Auth:SigningCertificates", "Auth:EncryptionCertificates"], problems.Select(p => p.Key));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void FR469_development_and_testing_start_with_ephemeral_keys(string environment)
    {
        Assert.Empty(AuthConfigurationRules.Check(Valid(), environment));
        Assert.True(AuthConfigurationRules.IsEphemeralEnvironment(environment));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("")]
    public void FR469_every_other_environment_needs_certificates(string environment) =>
        Assert.False(AuthConfigurationRules.IsEphemeralEnvironment(environment));

    [Fact]
    public void FR469_production_with_certificates_starts_and_loads_them()
    {
        var options = Valid(Certificate(), Certificate());

        Assert.Empty(AuthConfigurationRules.Check(options, "Production"));
        var startup = AuthStartup.Prepare(options, "Production");
        Assert.True(startup.CanStart);
        Assert.Equal(2, startup.SigningCertificates.Count);
        Assert.All(startup.SigningCertificates, c => Assert.True(c.HasPrivateKey));
        Assert.Equal(new Uri("https://auth.tevrin.test/"), startup.Issuer);
    }

    [Fact]
    public void FR469_a_certificate_with_the_wrong_password_stops_the_host_without_echoing_secrets()
    {
        var certificate = Certificate();
        certificate.Password = "wrong";

        var startup = AuthStartup.Prepare(Valid(certificate), "Production");

        var problem = Assert.Single(startup.Problems, p => p.Key == "Auth:SigningCertificates:0");
        Assert.DoesNotContain(certificate.Pfx!, problem.LogLine, StringComparison.Ordinal);
        Assert.DoesNotContain("wrong", problem.LogLine, StringComparison.Ordinal);
    }

    [Fact]
    public void FR469_a_non_rsa_certificate_stops_the_host() =>
        Assert.Contains(AuthStartup.Prepare(Valid(Certificate(rsa: false)), "Production").Problems, p => p.Key == "Auth:SigningCertificates:0");

    [Fact]
    public void FR469_an_entry_without_a_pfx_stops_the_host() =>
        Assert.Contains(AuthConfigurationRules.Check(Valid(new CertificateSetting()), "Development"), p => p.Key == "Auth:SigningCertificates");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("auth.tevrin.test")]
    [InlineData("ftp://auth.tevrin.test/")]
    [InlineData("https://auth.tevrin.test/?x=1")]
    [InlineData("http://auth.tevrin.test/")]
    public void FR468_the_issuer_is_a_configured_https_url_never_inferred(string? issuer)
    {
        var options = Valid(Certificate());
        options.Issuer = issuer;

        Assert.Contains(AuthConfigurationRules.Check(options, "Production"), p => p.Key == "Auth:Issuer");
    }

    [Theory]
    [InlineData("http://localhost:8081/", "http://localhost:8082/")]
    [InlineData("http://127.0.0.1:8081/", "http://127.0.0.1:8082/")]
    [InlineData("http://[::1]:8081/", "http://[::1]:8082/")]
    public void FR469_FR477_production_accepts_plain_http_on_a_loopback_issuer_when_allowed(string issuer, string audience)
    {
        var options = Valid(Certificate());
        options.Issuer = issuer;
        options.ConsumerAudience = audience;
        options.AllowLoopbackHttp = true;

        Assert.Empty(AuthConfigurationRules.Check(options, "Production"));
        Assert.True(AuthConfigurationRules.AllowsPlainHttp(options, "Production"));
    }

    [Fact]
    public void FR469_FR477_production_refuses_a_loopback_http_issuer_without_Auth_AllowLoopbackHttp()
    {
        var options = Valid(Certificate());
        options.Issuer = "http://localhost:8081/";
        options.ConsumerAudience = "http://localhost:8082/";

        Assert.Equal(["Auth:Issuer", "Auth:ConsumerAudience"], AuthConfigurationRules.Check(options, "Production").Select(p => p.Key));
        Assert.False(AuthConfigurationRules.AllowsPlainHttp(options, "Production"));
    }

    [Fact]
    public void FR469_FR477_production_refuses_a_non_loopback_http_issuer_and_requires_https()
    {
        var options = Valid(Certificate());
        options.Issuer = "http://auth.example.com/";
        options.AllowLoopbackHttp = true;

        Assert.Equal(["Auth:Issuer"], AuthConfigurationRules.Check(options, "Production").Select(p => p.Key));
        Assert.False(AuthConfigurationRules.AllowsPlainHttp(options, "Production"));
        Assert.False(AuthConfigurationRules.AllowsPlainHttp(Valid(), "Production"));
        Assert.True(AuthConfigurationRules.AllowsPlainHttp(options, "Development"));
    }

    [Fact]
    public void FR469_certificates_stay_required_with_a_loopback_issuer_outside_development()
    {
        var options = Valid();
        options.Issuer = "http://localhost:8081/";
        options.ConsumerAudience = "http://localhost:8082/";
        options.AllowLoopbackHttp = true;

        Assert.Equal(["Auth:SigningCertificates", "Auth:EncryptionCertificates"], AuthConfigurationRules.Check(options, "Production").Select(p => p.Key));
    }

    [Fact]
    public void FR469_the_consumer_audience_is_required()
    {
        var options = Valid(Certificate());
        options.ConsumerAudience = null;

        Assert.Equal(["Auth:ConsumerAudience"], AuthConfigurationRules.Check(options, "Production").Select(p => p.Key));
    }

    [Fact]
    public void FR471_tokens_and_authorizations_older_than_14_days_are_pruned_daily()
    {
        var now = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);

        Assert.Equal(new DateTimeOffset(2026, 12, 6, 3, 0, 0, TimeSpan.Zero), OpenIddictPruningService.Threshold(now));
        Assert.Equal(TimeSpan.FromDays(1), OpenIddictPruningService.Interval);
    }
}
