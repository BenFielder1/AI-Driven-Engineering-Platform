using System.Collections.Immutable;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using Tevrin.Auth.Account;
using Tevrin.Auth.Configuration;
using Tevrin.Auth.Hardening;
using Tevrin.Auth.Pages.Account;
using Tevrin.Auth.Server;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Apps;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-530–FR-534 (1.0.0, M108): the pure rules of web sign-in on the auth host: the web client's settings, the
/// authorize-request table (§4.123), the return-URL rule, the pages' CSP and links, the identity token's claims and the
/// shared account rules.</summary>
public class WebSignInRulesTests
{
    private const string Callback = "https://web.tevrin.test/api/auth/oidc/callback";

    private static AuthServerOptions Options(WebClientSettings client) => new()
    {
        Issuer = "https://auth.tevrin.test/",
        ConsumerAudience = "https://api.tevrin.test/",
        WebClient = client,
    };

    private static WebClientSettings Client(string? secret = "web-secret", params string[] redirectUris) => new()
    {
        ClientSecret = secret,
        RedirectUris = redirectUris.Length == 0 ? [Callback] : [.. redirectUris],
        PostLogoutRedirectUris = ["https://web.tevrin.test/"],
    };

    private static IEnumerable<AuthConfigurationProblem> WebProblems(WebClientSettings client, string environment) =>
        AuthConfigurationRules.Check(Options(client), environment)
            .Where(p => p.Key.StartsWith("Auth:WebClient", StringComparison.Ordinal) || p.Key == AuthConfigurationRules.PublicBaseUrlKey);

    // ---- FR-531: the web client's settings ----

    [Fact]
    public void FR531_production_without_the_web_client_secret_does_not_start_and_names_it()
    {
        var problems = WebProblems(Client(secret: null), "Production").ToList();

        var problem = Assert.Single(problems);
        Assert.Equal("Auth:WebClient:ClientSecret", problem.Key);
        Assert.Contains("Auth:WebClient:ClientSecret", problem.LogLine, StringComparison.Ordinal);
    }

    [Fact]
    public void FR531_production_needs_a_redirect_uri()
    {
        var client = Client();
        client.RedirectUris.Clear();

        Assert.Equal(["Auth:WebClient:RedirectUris"], WebProblems(client, "Production").Select(p => p.Key));
    }

    [Theory]
    [InlineData("https://www.tevrin.dev/api/auth/oidc/callback", true)]
    [InlineData("http://localhost:3000/api/auth/oidc/callback", true)]
    [InlineData("http://localhost:8080/api/auth/oidc/callback", true)]
    [InlineData("http://127.0.0.1:8080/api/auth/oidc/callback", true)]
    [InlineData("http://tevrin.benfielder.com/api/auth/oidc/callback", false)]
    [InlineData("https://www.tevrin.dev/api/auth/oidc/callback#x", false)]
    [InlineData("/api/auth/oidc/callback", false)]
    [InlineData("ftp://www.tevrin.dev/callback", false)]
    public void FR531_a_redirect_uri_must_be_https_except_on_a_loopback_host(string uri, bool allowed)
    {
        Assert.Equal(allowed, AuthConfigurationRules.RedirectUriProblem(uri) is null);
        var problems = WebProblems(Client("web-secret", uri), "Production").ToList();
        Assert.Equal(allowed, problems.Count == 0);
        if (!allowed)
        {
            Assert.Equal("Auth:WebClient:RedirectUris:0", Assert.Single(problems).Key);
        }
    }

    [Fact]
    public void FR531_a_plain_http_post_logout_uri_off_loopback_is_refused()
    {
        var client = Client();
        client.PostLogoutRedirectUris.Clear();
        client.PostLogoutRedirectUris.Add("http://www.tevrin.dev/");

        Assert.Equal(["Auth:WebClient:PostLogoutRedirectUris:0"], WebProblems(client, "Production").Select(p => p.Key));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void FR531_development_and_testing_start_without_the_secret_or_redirect_uris(string environment)
    {
        var client = Client(secret: null);
        client.RedirectUris.Clear();

        Assert.Empty(WebProblems(client, environment));
    }

    [Theory]
    [InlineData("app_0123456789abcdef")]
    [InlineData("APP_x")]
    [InlineData("")]
    public void FR531_the_client_id_cannot_be_blank_or_look_like_a_developer_app(string clientId)
    {
        var client = Client();
        client.ClientId = clientId;

        Assert.Equal(["Auth:WebClient:ClientId"], WebProblems(client, "Development").Select(p => p.Key));
    }

    [Fact]
    public void FR531_the_web_client_id_is_reserved_no_app_client_id_can_equal_it()
    {
        Assert.Equal("tevrin-web", new WebClientSettings().ClientId);
        Assert.Equal(DeveloperAppRules.ClientIdPrefix, AuthConfigurationRules.AppClientIdPrefix);
        Assert.All(Enumerable.Range(0, 20).Select(_ => DeveloperAppRules.FormatClientId(System.Security.Cryptography.RandomNumberGenerator.GetBytes(DeveloperAppRules.ClientIdBytes))), id =>
        {
            Assert.StartsWith(DeveloperAppRules.ClientIdPrefix, id, StringComparison.Ordinal);
            Assert.NotEqual(WebClientSettings.DefaultClientId, id);
        });
    }

    [Fact]
    public void FR531_problems_never_echo_the_secret()
    {
        var client = Client("super-secret-value", "http://www.tevrin.dev/callback");

        Assert.All(AuthConfigurationRules.Check(Options(client), "Production"), p => Assert.DoesNotContain("super-secret-value", p.LogLine, StringComparison.Ordinal));
    }

    [Fact]
    public void FR532_a_malformed_public_base_url_stops_the_host()
    {
        var problems = AuthConfigurationRules.Check(Options(Client()), "Production", new AuthAppOptions { PublicBaseUrl = "not a url" });

        Assert.Contains(problems, p => p.Key == "App:PublicBaseUrl");
    }

    [Fact]
    public void FR531_the_client_descriptor_is_confidential_implicit_consent_pkce_and_the_code_flow_only()
    {
        var client = Client();
        client.RedirectUris.Add("http://localhost:3000/api/auth/oidc/callback");

        var descriptor = WebClientSync.Descriptor(client);

        Assert.Equal("tevrin-web", descriptor.ClientId);
        Assert.Equal(ClientTypes.Confidential, descriptor.ClientType);
        Assert.Equal(ConsentTypes.Implicit, descriptor.ConsentType);
        Assert.Equal([Requirements.Features.ProofKeyForCodeExchange], descriptor.Requirements);
        Assert.Equal(
            new HashSet<string>
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.EndSession,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + Scopes.OpenId,
                Permissions.Scopes.Email,
                Permissions.Scopes.Profile,
            },
            descriptor.Permissions);
        Assert.DoesNotContain(Permissions.GrantTypes.ClientCredentials, descriptor.Permissions);
        Assert.DoesNotContain(Permissions.GrantTypes.RefreshToken, descriptor.Permissions);
        Assert.Equal([new Uri(Callback), new Uri("http://localhost:3000/api/auth/oidc/callback")], descriptor.RedirectUris);
        Assert.Equal([new Uri("https://web.tevrin.test/")], descriptor.PostLogoutRedirectUris);
    }

    // ---- FR-530, FR-531, §4.123: the authorize-request table ----

    private static AuthorizeRequestFacts Request(
        string? clientId = "tevrin-web",
        string? redirectUri = Callback,
        string? responseType = "code",
        string? responseMode = null,
        string? scope = "openid email profile",
        string? codeChallenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
        string? codeChallengeMethod = "S256") =>
        new(clientId, redirectUri, responseType, responseMode, scope, codeChallenge, codeChallengeMethod);

    [Fact]
    public void FR530_section_4_123_a_web_client_request_with_a_registered_uri_and_an_S256_challenge_continues()
    {
        Assert.Equal(AuthorizeOutcome.Continue, AuthorizeRequestRules.Evaluate(Request(), Client()).Outcome);
        Assert.Equal(AuthorizeOutcome.Continue, AuthorizeRequestRules.Evaluate(Request(responseMode: "query", scope: "openid"), Client()).Outcome);
    }

    [Fact]
    public void FR530_FR531_section_4_123_a_developer_apps_client_id_gets_unauthorized_client_on_the_error_page()
    {
        var decision = AuthorizeRequestRules.Evaluate(Request(clientId: "app_0123456789abcdef0123456789abcdef"), Client());

        Assert.Equal(AuthorizeOutcome.ErrorPage, decision.Outcome);
        Assert.Equal("unauthorized_client", decision.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("someone-else")]
    [InlineData("TEVRIN-WEB")]
    public void FR530_section_4_123_an_unknown_client_gets_the_error_page(string? clientId)
    {
        var decision = AuthorizeRequestRules.Evaluate(Request(clientId: clientId), Client());

        Assert.Equal(AuthorizeOutcome.ErrorPage, decision.Outcome);
        Assert.Equal("unknown_client", decision.Error);
    }

    [Theory]
    [InlineData("https://evil.example/api/auth/oidc/callback")]
    [InlineData("https://web.tevrin.test/api/auth/oidc/callback/")]
    [InlineData("https://web.tevrin.test/api/auth/oidc/callback?x=1")]
    [InlineData("HTTPS://web.tevrin.test/api/auth/oidc/callback")]
    [InlineData(null)]
    public void FR530_section_4_123_an_unregistered_redirect_uri_gets_the_error_page_and_no_redirect(string? redirectUri)
    {
        // Even with every other parameter wrong, an unregistered redirect_uri is never redirected to.
        var decision = AuthorizeRequestRules.Evaluate(Request(redirectUri: redirectUri, codeChallenge: null), Client());

        Assert.Equal(AuthorizeOutcome.ErrorPage, decision.Outcome);
        Assert.Equal("invalid_redirect_uri", decision.Error);
    }

    [Theory]
    [InlineData(null, "S256")]
    [InlineData("", "S256")]
    [InlineData("challenge", "plain")]
    [InlineData("challenge", null)]
    [InlineData("challenge", "s256")]
    public void FR530_section_4_123_no_code_challenge_or_a_plain_one_redirects_with_invalid_request(string? challenge, string? method)
    {
        var decision = AuthorizeRequestRules.Evaluate(Request(codeChallenge: challenge, codeChallengeMethod: method), Client());

        Assert.Equal(AuthorizeOutcome.RedirectError, decision.Outcome);
        Assert.Equal("invalid_request", decision.Error);
    }

    [Theory]
    [InlineData("token", null, "openid", "unsupported_response_type")]
    [InlineData("code id_token", null, "openid", "unsupported_response_type")]
    [InlineData("id_token", null, "openid", "unsupported_response_type")]
    [InlineData("code", "fragment", "openid", "invalid_request")]
    [InlineData("code", "form_post", "openid", "invalid_request")]
    [InlineData("code", null, "email profile", "invalid_scope")]
    [InlineData("code", null, "openid offline_access", "invalid_scope")]
    [InlineData("code", null, "openid pack:coach", "invalid_scope")]
    [InlineData("code", null, null, "invalid_scope")]
    public void FR530_no_implicit_hybrid_other_response_modes_or_other_scopes(string responseType, string? responseMode, string? scope, string error)
    {
        var decision = AuthorizeRequestRules.Evaluate(Request(responseType: responseType, responseMode: responseMode, scope: scope), Client());

        Assert.Equal(AuthorizeOutcome.RedirectError, decision.Outcome);
        Assert.Equal(error, decision.Error);
    }

    [Fact]
    public void FR530_an_error_redirect_carries_the_error_and_the_state_to_the_registered_uri()
    {
        var url = new Uri(AuthorizeRequestRules.ErrorRedirect(Callback, "invalid_request", "The code_challenge parameter is required.", "st&te"));

        Assert.Equal(Callback, url.GetLeftPart(UriPartial.Path));
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("invalid_request", query["error"].ToString());
        Assert.Equal("st&te", query["state"].ToString());
        Assert.False(query.ContainsKey("code"));
    }

    // ---- FR-532, §4.123: the pages' return URL, links, CSP and copy ----

    [Theory]
    [InlineData("/connect/authorize?client_id=tevrin-web&response_type=code", true)]
    [InlineData("/connect/authorize?", true)]
    [InlineData("https://evil.example", false)]
    [InlineData("https://auth.tevrin.test/connect/authorize?client_id=tevrin-web", false)]
    [InlineData("//evil.example/connect/authorize?x", false)]
    [InlineData("/connect/authorize", false)]
    [InlineData("/connect/authorizex?a=b", false)]
    [InlineData("/connect/token?a=b", false)]
    [InlineData("/account/signin", false)]
    [InlineData("/connect/authorize?a=b\\evil", false)]
    [InlineData("/connect/authorize?a=b\r\nLocation: x", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void FR532_section_4_123_a_return_url_is_followed_only_when_it_is_a_local_authorize_request(string? returnUrl, bool followed)
    {
        Assert.Equal(followed, AuthReturnUrls.IsAuthorizeRequest(returnUrl));
        Assert.Equal(followed ? returnUrl : null, AuthReturnUrls.Followable(returnUrl));
    }

    [Fact]
    public void FR532_a_very_long_return_url_is_not_followed() =>
        Assert.False(AuthReturnUrls.IsAuthorizeRequest("/connect/authorize?" + new string('a', AuthReturnUrls.MaxLength)));

    [Fact]
    public void FR532_FR540_the_pages_csp_is_the_spec_policy_with_the_web_origin()
    {
        var origins = AuthPageHeaders.WebOrigins("https://www.tevrin.dev", ["https://www.tevrin.dev/api/auth/oidc/callback"]);

        Assert.Equal(["https://www.tevrin.dev"], origins);
        Assert.Equal(
            "default-src 'none'; style-src 'self'; img-src 'self'; font-src 'self'; form-action 'self' https://www.tevrin.dev; frame-ancestors 'none'; base-uri 'none'",
            AuthPageHeaders.ContentSecurityPolicy(origins));
    }

    [Fact]
    public void FR532_web_origins_come_from_the_public_base_url_and_the_redirect_uris()
    {
        Assert.Equal(
            ["http://localhost:3000", "https://www.tevrin.dev"],
            AuthPageHeaders.WebOrigins("http://localhost:3000/", ["https://www.tevrin.dev/api/auth/oidc/callback", "http://localhost:3000/api/auth/oidc/callback"]));
        Assert.Empty(AuthPageHeaders.WebOrigins(null, []));
    }

    [Theory]
    [InlineData("https://www.tevrin.dev", "https://www.tevrin.dev/")]
    [InlineData("https://www.tevrin.dev/", "https://www.tevrin.dev/")]
    [InlineData(null, "https://web.tevrin.test/")]
    public void FR532_the_go_to_tevrin_link_is_the_public_base_url_or_the_redirect_origin(string? publicBaseUrl, string home) =>
        Assert.Equal(home, AuthWebLinks.HomeUrl(publicBaseUrl, [Callback]));

    [Fact]
    public void FR532_with_nothing_configured_the_link_is_the_root() =>
        Assert.Equal("/", AuthWebLinks.HomeUrl(null, []));

    [Theory]
    [InlineData("unauthorized_client")]
    [InlineData("unknown_client")]
    [InlineData("invalid_redirect_uri")]
    public void FR532_the_error_page_has_a_sentence_for_each_case(string reason)
    {
        var message = ErrorModel.MessageFor(reason);

        Assert.NotEqual(ErrorModel.Fallback, message);
        Assert.EndsWith(".", message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR532_section_7_2_copy_is_verbatim()
    {
        Assert.Equal("Email or password is incorrect.", SignInModel.IncorrectCredentials);
        Assert.Equal("Too many attempts. Try again in 5 minutes.", SignInModel.LockedOut);
        Assert.Equal("Too many requests. Wait a minute and try again.", AccountPageModel.TooManyRequests);
        Assert.Equal("An account with this email already exists.", RegisterModel.EmailTaken);
        Assert.Equal(ErrorModel.Fallback, ErrorModel.MessageFor("anything-else"));
    }

    // ---- FR-530: the identity token's claims ----

    [Fact]
    public void FR530_the_identity_token_carries_sub_email_name_auth_time_amr_and_idp_and_nothing_goes_to_the_access_token()
    {
        var user = new AppUser { Email = "ada@tevrin.test", Name = "Ada", EmailConfirmed = true };
        var session = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(IdpSession.AmrClaim, "pwd"), new Claim(IdpSession.IdpClaim, "local"), new Claim(IdpSession.AuthTimeClaim, "1765530000")],
            IdpSession.Scheme));

        var principal = AuthorizeEndpoints.Principal(user, session, ["openid", "email", "profile", "pack:coach"]);

        Assert.Equal(user.Id.ToString(), principal.GetClaim(Claims.Subject));
        Assert.Equal("ada@tevrin.test", principal.GetClaim(Claims.Email));
        var emailVerified = Assert.Single(principal.Claims, c => c.Type == Claims.EmailVerified);
        Assert.Equal(ClaimValueTypes.Boolean, emailVerified.ValueType);
        Assert.True(bool.Parse(emailVerified.Value));
        Assert.Equal("Ada", principal.GetClaim(Claims.Name));
        Assert.Equal("1765530000", principal.GetClaim(Claims.AuthenticationTime));
        Assert.Contains("pwd", principal.GetClaim(Claims.AuthenticationMethodReference), StringComparison.Ordinal);
        Assert.Equal("local", principal.GetClaim("idp"));
        Assert.Equal(["email", "openid", "profile"], principal.GetScopes().Order(StringComparer.Ordinal));
        Assert.Empty(principal.GetResources());
        Assert.Empty(principal.GetAudiences());
        Assert.All(principal.Claims.Where(c => c.Type != Claims.Private.Scope), c =>
            Assert.Equal([Destinations.IdentityToken], c.GetDestinations()));
    }

    [Fact]
    public void FR530_without_email_or_profile_scopes_only_the_session_claims_are_issued()
    {
        var user = new AppUser { Email = "ada@tevrin.test", Name = "Ada" };
        var session = new ClaimsPrincipal(new ClaimsIdentity([new Claim(IdpSession.AuthTimeClaim, "1")], IdpSession.Scheme));

        var principal = AuthorizeEndpoints.Principal(user, session, ImmutableArray.Create("openid"));

        Assert.Null(principal.GetClaim(Claims.Email));
        Assert.Null(principal.GetClaim(Claims.Name));
        Assert.Equal("local", principal.GetClaim("idp"));
        Assert.Contains("pwd", principal.GetClaim(Claims.AuthenticationMethodReference), StringComparison.Ordinal);
    }

    // ---- FR-533, FR-534: accounts and the session ----

    [Fact]
    public void FR533_identity_rules_are_8_characters_with_a_digit_and_lockout_for_5_minutes_after_10_failures()
    {
        var options = new IdentityOptions();

        TevrinIdentity.Configure(options);

        Assert.Equal(8, options.Password.RequiredLength);
        Assert.True(options.Password.RequireDigit);
        Assert.False(options.Password.RequireNonAlphanumeric);
        Assert.False(options.Password.RequireUppercase);
        Assert.Equal(10, options.Lockout.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(5), options.Lockout.DefaultLockoutTimeSpan);
        Assert.True(options.Lockout.AllowedForNewUsers);
        Assert.True(options.User.RequireUniqueEmail);
    }

    [Theory]
    [InlineData("password1", true)]
    [InlineData("12345678", false)]
    [InlineData(null, false)]
    public async Task FR533_a_password_needs_a_letter(string? password, bool valid)
    {
        var result = await new LetterPasswordValidator().ValidateAsync(null!, new AppUser(), password);

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public void FR533_the_idp_session_cookie_is_tevrin_idp_for_14_days_with_the_stamp_checked_every_30_minutes()
    {
        Assert.Equal("tevrin.idp", IdpSession.CookieName);
        Assert.Equal(TimeSpan.FromDays(14), IdpSession.Lifetime);
        Assert.Equal(TimeSpan.FromMinutes(30), IdpSession.SecurityStampInterval);
        Assert.Equal(IdpSession.Scheme, IdentityConstants.ApplicationScheme);
    }

    [Fact]
    public async Task FR533_a_security_stamp_refresh_keeps_amr_idp_and_auth_time()
    {
        var current = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(IdpSession.AmrClaim, "ext"), new Claim(IdpSession.IdpClaim, "github"), new Claim(IdpSession.AuthTimeClaim, "42"), new Claim("other", "x")],
            IdpSession.Scheme));
        var refreshed = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u")], IdpSession.Scheme));

        await IdpSession.KeepSessionClaimsAsync(new SecurityStampRefreshingPrincipalContext { CurrentPrincipal = current, NewPrincipal = refreshed });

        Assert.Equal("ext", refreshed.FindFirstValue(IdpSession.AmrClaim));
        Assert.Equal("github", refreshed.FindFirstValue(IdpSession.IdpClaim));
        Assert.Equal("42", refreshed.FindFirstValue(IdpSession.AuthTimeClaim));
        Assert.Null(refreshed.FindFirstValue("other"));
    }

    [Fact]
    public void FR534_the_auth_key_ring_has_its_own_application_name() =>
        Assert.Equal("tevrin-auth", AuthKeyRing.ApplicationName);
}
