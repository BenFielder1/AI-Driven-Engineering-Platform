using Tevrin.Api.Auth;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-535, FR-536, FR-538, FR-539 (1.0.0, M109): <c>api</c> as the OpenID Connect client <c>tevrin-web</c>.</summary>
public class ApiWebClientRulesTests
{
    private static WebSignInOptions Options(string? issuer = "https://auth.tevrin.test/", string? secret = "web-secret", string clientId = "tevrin-web", string? metadata = null) =>
        new()
        {
            Issuer = issuer,
            MetadataAddress = metadata,
            WebClient = { ClientId = clientId, ClientSecret = secret },
        };

    // ---- Options validation (D-1.0.0-85) ----

    [Fact]
    public void FR535_production_with_issuer_and_secret_starts_with_the_default_discovery_address()
    {
        Assert.Empty(WebSignInRules.Check(Options(), "Production"));
        var settings = WebSignInRules.Settings(Options(), "Production")!;

        Assert.Equal("https://auth.tevrin.test/", settings.Issuer.AbsoluteUri);
        Assert.Equal("https://auth.tevrin.test/.well-known/openid-configuration", settings.MetadataAddress.AbsoluteUri);
        Assert.Equal("tevrin-web", settings.ClientId);
    }

    [Fact]
    public void FR535_production_without_the_secret_does_not_start_and_names_the_setting_not_a_value()
    {
        var problems = WebSignInRules.Check(Options(secret: null), "Production");

        var problem = Assert.Single(problems);
        Assert.Equal(WebSignInRules.ClientSecretKey, problem.Key);
        Assert.StartsWith("The API won't start: Auth:WebClient:ClientSecret", problem.LogLine, StringComparison.Ordinal);
        Assert.Null(WebSignInRules.Settings(Options(secret: null), "Production"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://auth.tevrin.test/")]
    [InlineData("not a url")]
    public void FR535_production_needs_an_https_issuer(string? issuer) =>
        Assert.Contains(WebSignInRules.Check(Options(issuer: issuer), "Production"), p => p.Key == WebSignInRules.IssuerKey);

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void FR535_development_and_testing_start_without_issuer_or_secret_on_the_local_auth_host(string environment)
    {
        Assert.Empty(WebSignInRules.Check(Options(issuer: null, secret: null), environment));
        Assert.Equal(WebSignInRules.DevelopmentIssuer, WebSignInRules.Settings(Options(issuer: null, secret: null), environment)!.Issuer.AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("app_0123")]
    public void FR535_the_client_id_cannot_be_blank_or_a_developer_apps(string clientId) =>
        Assert.Contains(WebSignInRules.Check(Options(clientId: clientId), "Production"), p => p.Key == WebSignInRules.ClientIdKey);

    [Fact]
    public void FR535_problems_never_echo_the_secret()
    {
        var problems = WebSignInRules.Check(Options(issuer: "http://x/", clientId: "app_x", secret: "super-secret-value"), "Production");

        Assert.NotEmpty(problems);
        Assert.DoesNotContain(problems, p => p.LogLine.Contains("super-secret-value", StringComparison.Ordinal));
    }

    [Fact]
    public void FR535_D_1_0_0_63_a_private_metadata_address_takes_the_back_channel_requests_to_the_issuer()
    {
        var settings = WebSignInRules.Settings(Options(metadata: "https://auth.internal:8443/.well-known/openid-configuration"), "Production")!;

        Assert.Equal(
            "https://auth.internal:8443/connect/token",
            WebSignInRules.Backchannel(new Uri("https://auth.tevrin.test/connect/token"), settings).AbsoluteUri);
        Assert.Equal(
            "https://elsewhere.test/x",
            WebSignInRules.Backchannel(new Uri("https://elsewhere.test/x"), settings).AbsoluteUri);
    }

    // ---- The identity token ----

    private static string B64(string json) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Fact]
    public void FR535_a_signed_identity_token_passes_the_signature_requirement() =>
        Assert.True(WebSignInRules.IsSignedJwt(B64("""{"alg":"RS256","kid":"k1"}""") + "." + B64("""{"sub":"x"}""") + ".c2lnbmF0dXJl"));

    [Theory]
    [InlineData("""{"alg":"none"}""", "")]
    [InlineData("""{"alg":"none"}""", "c2ln")]
    [InlineData("""{"alg":"NONE"}""", "c2ln")]
    [InlineData("""{"typ":"JWT"}""", "c2ln")]
    [InlineData("""{"alg":""}""", "c2ln")]
    [InlineData("""{"alg":"RS256"}""", "")]
    public void FR535_an_unsigned_identity_token_is_refused(string header, string signature) =>
        Assert.False(WebSignInRules.IsSignedJwt(B64(header) + "." + B64("""{"sub":"x"}""") + "." + signature));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a.b")]
    [InlineData("a.b.c.d.e")]
    [InlineData("!!!.e30.c2ln")]
    [InlineData("WyJ4Il0.e30.c2ln")]
    public void FR535_a_malformed_identity_token_is_refused(string? token) =>
        Assert.False(WebSignInRules.IsSignedJwt(token));

    // ---- Addresses ----

    [Theory]
    [InlineData("https://web.tevrin.test", "https://web.tevrin.test/api/auth/oidc/callback")]
    [InlineData("https://web.tevrin.test/", "https://web.tevrin.test/api/auth/oidc/callback")]
    public void FR535_the_redirect_uri_comes_from_the_public_base_url(string publicBaseUrl, string redirectUri) =>
        Assert.Equal(redirectUri, WebSignInRules.RedirectUri(publicBaseUrl));

    [Fact]
    public void FR535_FR538_the_sign_in_url_carries_the_return_url_and_prompt_create()
    {
        Assert.Equal("/api/auth/signin?returnUrl=%2Fbuild%2F42%3Ftab%3Dgates", WebSignInRules.SignInUrl("/build/42?tab=gates"));
        Assert.Equal("/api/auth/signin?returnUrl=%2Fhome&prompt=create", WebSignInRules.SignInUrl("/home", create: true));
        Assert.Equal("/login?error=SIGN_IN_FAILED", WebSignInRules.FailureUrl);
    }

    [Theory]
    [InlineData("/build/42?tab=gates", "/build/42?tab=gates")]
    [InlineData("//evil.example/x", "/home")]
    [InlineData("https://evil.example/", "/home")]
    [InlineData("/\\evil.example", "/home")]
    [InlineData("/login?returnUrl=%2Fhome", "/home")]
    [InlineData("/register", "/home")]
    [InlineData("/api/auth/signin", "/home")]
    [InlineData("/API/projects", "/home")]
    [InlineData("/logins-history", "/logins-history")]
    [InlineData(null, "/home")]
    public void FR535_the_callback_returns_only_to_a_local_page_that_is_not_sign_in_or_the_api(string? returnUrl, string expected) =>
        Assert.Equal(expected, ReturnUrls.Sanitize(returnUrl));

    [Theory]
    [InlineData("https://auth.tevrin.test/", "https://web.tevrin.test")]
    [InlineData("https://auth.tevrin.test", "https://web.tevrin.test/")]
    public void FR536_sign_out_returns_the_end_session_url_with_the_client_and_the_web_home(string issuer, string publicBaseUrl) =>
        Assert.Equal(
            "https://auth.tevrin.test/connect/endsession?client_id=tevrin-web&post_logout_redirect_uri=https%3A%2F%2Fweb.tevrin.test%2F",
            WebSignInUrls.EndSession(new Uri(issuer), "tevrin-web", WebSignInUrls.WebHome(publicBaseUrl)));

    // ---- The testing seam (D-1.0.0-76) ----

    [Theory]
    [InlineData("Testing", false, TestingSeamDecision.Mapped)]
    [InlineData("Testing", true, TestingSeamDecision.Mapped)]
    [InlineData("Development", true, TestingSeamDecision.Mapped)]
    [InlineData("Development", false, TestingSeamDecision.NotMapped)]
    [InlineData("Production", false, TestingSeamDecision.NotMapped)]
    [InlineData("Production", true, TestingSeamDecision.Refused)]
    [InlineData("Staging", true, TestingSeamDecision.Refused)]
    public void FR539_the_seam_is_mapped_only_in_testing_or_the_e2e_mode_and_refuses_elsewhere(string environment, bool e2eMode, TestingSeamDecision decision) =>
        Assert.Equal(decision, TestingSignIn.Decide(environment, e2eMode));

    [Fact]
    public void FR539_the_refusal_names_the_setting() =>
        Assert.Contains("Testing:SignInSeam", TestingSignIn.RefusalMessage, StringComparison.Ordinal);
}
