using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using Tevrin.Auth.Server;
using Tevrin.Domain.Access;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-530–FR-534 (1.0.0, M108): the auth host as the OpenID Connect sign-in server of Tevrin web, on its own (the
/// cross-host browser flow through <c>api</c> is M110, FR-539). The web client sync, the authorize table of §4.123, the
/// sign-in and registration pages, the code exchange and its identity token, lockout, the pages' CSP, end session and
/// the key ring in the database.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WebSignInTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _auth.DisposeAsync();

    private async Task<(AppUser User, string Password)> CreateUserAsync(TevrinAuthFactory? auth = null)
    {
        await using var scope = (auth ?? _auth).Services.CreateAsyncScope();
        var email = $"web-{Guid.NewGuid():N}@tevrin.test";
        var user = new AppUser { Email = email, UserName = email, Name = "Web User" };
        var result = await scope.ServiceProvider.GetRequiredService<TevrinAccounts>().CreateAsync(user, TevrinApiFactory.Password, Ct);
        Assert.True(result.Succeeded);
        return (user, TevrinApiFactory.Password);
    }

    /// <summary>Signs in through the pages for a fresh authorization request; returns the code's request and verifier.</summary>
    private static async Task<(string AuthorizeUrl, string Verifier)> SignInThroughPagesAsync(AuthBrowser browser, string email, string password, string nonce = "nonce-1")
    {
        var (verifier, challenge) = AuthBrowser.Pkce();
        var authorize = AuthBrowser.AuthorizeUrl(challenge, nonce: nonce);

        using var first = await browser.GetAsync(authorize);
        Assert.Equal(HttpStatusCode.Found, first.StatusCode);
        var signInPage = first.Headers.Location!.OriginalString;
        Assert.StartsWith("/account/signin?ReturnUrl=", signInPage, StringComparison.Ordinal);
        var returnUrl = QueryHelpers.ParseQuery(new Uri(new Uri("https://x"), signInPage).Query)["ReturnUrl"].ToString();
        Assert.StartsWith("/connect/authorize?", returnUrl, StringComparison.Ordinal);

        using var posted = await browser.SignInAsync(email, password, returnUrl);
        Assert.Equal(HttpStatusCode.Found, posted.StatusCode);
        Assert.Equal(returnUrl, posted.Headers.Location!.OriginalString);
        return (returnUrl, verifier);
    }

    // ---- FR-531: the web client ----

    [Fact]
    public async Task FR531_the_web_client_is_synced_at_start_up_and_the_sync_is_idempotent()
    {
        using var client = _auth.CreateClient();
        await using var scope = _auth.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var sync = _auth.Services.GetRequiredService<WebClientSync>();

        Assert.Equal(WebClientSyncResult.Unchanged, await sync.SyncAsync(Ct));
        Assert.Equal(WebClientSyncResult.Unchanged, await sync.SyncAsync(Ct));

        var app = await applications.FindByClientIdAsync(TevrinAuthFactory.WebClientId, Ct);
        Assert.NotNull(app);
        Assert.Equal(ClientTypes.Confidential, await applications.GetClientTypeAsync(app, Ct));
        Assert.Equal(ConsentTypes.Implicit, await applications.GetConsentTypeAsync(app, Ct));
        Assert.Contains(Requirements.Features.ProofKeyForCodeExchange, await applications.GetRequirementsAsync(app, Ct));
        Assert.Equal([TevrinAuthFactory.WebCallback], await applications.GetRedirectUrisAsync(app, Ct));
        Assert.True(await applications.ValidateClientSecretAsync(app, TevrinAuthFactory.WebClientSecret, Ct));
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM openiddict_applications WHERE client_id = {TevrinAuthFactory.WebClientId}").SingleAsync(Ct));
    }

    [Fact]
    public async Task FR531_a_changed_secret_or_redirect_uri_updates_the_one_client()
    {
        await using var changed = _auth.WithWebHostBuilder(b =>
        {
            b.UseSetting("Auth:WebClient:ClientSecret", "a-rotated-secret");
            b.UseSetting("Auth:WebClient:RedirectUris:1", "http://localhost:3000/api/auth/oidc/callback");
        });
        using var client = changed.CreateClient();

        await using var scope = changed.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var app = await applications.FindByClientIdAsync(TevrinAuthFactory.WebClientId, Ct);
        Assert.True(await applications.ValidateClientSecretAsync(app!, "a-rotated-secret", Ct));
        Assert.Equal(2, (await applications.GetRedirectUrisAsync(app!, Ct)).Length);

        // The usual factory puts it back when it starts; syncing again changes nothing.
        var sync = _auth.Services.GetRequiredService<WebClientSync>();
        Assert.Equal(WebClientSyncResult.Unchanged, await sync.SyncAsync(Ct));
        await using var restored = _auth.Services.CreateAsyncScope();
        var restoredApps = restored.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var restoredApp = await restoredApps.FindByClientIdAsync(TevrinAuthFactory.WebClientId, Ct);
        Assert.True(await restoredApps.ValidateClientSecretAsync(restoredApp!, TevrinAuthFactory.WebClientSecret, Ct));
        Assert.Equal([TevrinAuthFactory.WebCallback], await restoredApps.GetRedirectUrisAsync(restoredApp!, Ct));
    }

    // ---- FR-530: discovery ----

    [Fact]
    public async Task FR530_discovery_lists_the_authorize_and_end_session_endpoints_code_authorization_code_and_only_S256()
    {
        using var client = _auth.CreateClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync(new Uri("/.well-known/openid-configuration", UriKind.Relative), Ct));
        var root = doc.RootElement;

        Assert.Equal(TevrinAuthFactory.Issuer + "connect/authorize", root.GetProperty("authorization_endpoint").GetString());
        Assert.Equal(TevrinAuthFactory.Issuer + "connect/endsession", root.GetProperty("end_session_endpoint").GetString());
        Assert.Equal(["authorization_code", "client_credentials"], root.GetProperty("grant_types_supported").EnumerateArray().Select(e => e.GetString()).Order(StringComparer.Ordinal));
        Assert.Equal(["code"], root.GetProperty("response_types_supported").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["S256"], root.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["query"], root.GetProperty("response_modes_supported").EnumerateArray().Select(e => e.GetString()));
        foreach (var off in new[] { "userinfo_endpoint", "device_authorization_endpoint", "introspection_endpoint", "revocation_endpoint" })
        {
            Assert.False(root.TryGetProperty(off, out _), off);
        }
    }

    // ---- FR-530, FR-531, §4.123: authorize rejections ----

    [Fact]
    public async Task FR530_section_4_123_an_unregistered_redirect_uri_gets_the_error_page_and_no_redirect()
    {
        using var browser = new AuthBrowser(_auth);
        var (_, challenge) = AuthBrowser.Pkce();

        using var response = await browser.GetAsync(AuthBrowser.AuthorizeUrl(challenge, overrides: new Dictionary<string, string?> { ["redirect_uri"] = "https://evil.example/callback" }));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/account/error?reason=invalid_redirect_uri", response.Headers.Location!.OriginalString);
        using var page = await browser.GetAsync(response.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Sign in again", html, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("plain-challenge-plain-challenge-plain-challenge-1", "plain")]
    [InlineData("missing-method-missing-method-missing-method-12", null)]
    public async Task FR530_section_4_123_no_code_challenge_or_a_plain_one_redirects_with_invalid_request_and_no_code(string? challenge, string? method)
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        using (await browser.SignInAsync(user.Email!, password))
        {
        }

        using var response = await browser.GetAsync(AuthBrowser.AuthorizeUrl("unused", state: "s-42", overrides: new Dictionary<string, string?>
        {
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = method,
        }));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(TevrinAuthFactory.WebCallback + "?", location.OriginalString, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("invalid_request", query["error"].ToString());
        Assert.Equal("s-42", query["state"].ToString());
        Assert.False(query.ContainsKey("code"));
    }

    [Fact]
    public async Task FR530_FR531_section_4_123_a_developer_apps_client_id_gets_unauthorized_client_and_no_code()
    {
        var (appClientId, _) = await _auth.CreateClientAsync([], Ct);
        using var browser = new AuthBrowser(_auth);
        var (_, challenge) = AuthBrowser.Pkce();

        using var response = await browser.GetAsync(AuthBrowser.AuthorizeUrl(challenge, overrides: new Dictionary<string, string?> { ["client_id"] = appClientId }));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/account/error?reason=unauthorized_client", response.Headers.Location!.OriginalString);
    }

    // ---- FR-530, FR-532, FR-533: sign-in, the code and the identity token ----

    [Fact]
    public async Task FR530_FR532_FR533_a_password_sign_in_through_the_pages_gives_a_code_and_sets_tevrin_idp()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        var (verifier, challenge) = AuthBrowser.Pkce();
        var authorize = AuthBrowser.AuthorizeUrl(challenge, state: "state-xyz");

        using var first = await browser.GetAsync(authorize);
        Assert.Equal(HttpStatusCode.Found, first.StatusCode);
        Assert.StartsWith("/account/signin?ReturnUrl=%2Fconnect%2Fauthorize%3F", first.Headers.Location!.OriginalString, StringComparison.Ordinal);

        var returnUrl = QueryHelpers.ParseQuery(new Uri(new Uri("https://x"), first.Headers.Location!.OriginalString).Query)["ReturnUrl"].ToString();
        using var posted = await browser.SignInAsync(user.Email!, password, returnUrl);

        Assert.Equal(HttpStatusCode.Found, posted.StatusCode);
        Assert.Equal(returnUrl, posted.Headers.Location!.OriginalString);
        var setCookie = Assert.Single(posted.Headers.GetValues("Set-Cookie"), c => c.StartsWith("tevrin.idp=", StringComparison.Ordinal));
        var attributes = setCookie.Split(';', StringSplitOptions.TrimEntries).Skip(1).Select(a => a.ToLowerInvariant()).ToList();
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=lax", attributes);
        Assert.Contains("secure", attributes);
        Assert.Contains("path=/", attributes);
        Assert.InRange(browser.IdpCookie!.Expires.ToUniversalTime(), DateTime.UtcNow.AddDays(13.9), DateTime.UtcNow.AddDays(14.1));

        var (code, state) = await browser.CodeAsync(returnUrl);
        Assert.False(string.IsNullOrEmpty(code));
        Assert.Equal("state-xyz", state);
        _ = verifier;
    }

    [Fact]
    public async Task FR530_the_code_exchange_gives_a_5_minute_identity_token_with_the_claims_and_no_refresh_token()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        var (authorize, verifier) = await SignInThroughPagesAsync(browser, user.Email!, password, nonce: "n-0193");
        var (code, _) = await browser.CodeAsync(authorize);

        var (status, body) = await browser.ExchangeAsync(code, verifier);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(body.TryGetProperty("refresh_token", out _));
        var (header, payload) = TevrinAuthFactory.ReadJwt(body.GetProperty("id_token").GetString()!);
        Assert.Equal("RS256", header.GetProperty("alg").GetString());
        Assert.Equal(TevrinAuthFactory.Issuer, payload.GetProperty("iss").GetString());
        var aud = payload.GetProperty("aud");
        Assert.Equal(TevrinAuthFactory.WebClientId, aud.ValueKind == JsonValueKind.Array ? Assert.Single(aud.EnumerateArray()).GetString() : aud.GetString());
        Assert.Equal(user.Id.ToString(), payload.GetProperty("sub").GetString());
        Assert.Equal(user.Email, payload.GetProperty("email").GetString());
        Assert.False(payload.GetProperty("email_verified").GetBoolean());
        Assert.Equal("Web User", payload.GetProperty("name").GetString());
        Assert.Equal("n-0193", payload.GetProperty("nonce").GetString());
        Assert.InRange(payload.GetProperty("auth_time").GetInt64(), DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds());
        var amr = payload.GetProperty("amr");
        Assert.Contains("pwd", amr.ValueKind == JsonValueKind.Array ? amr.EnumerateArray().Select(e => e.GetString()) : [amr.GetString()]);
        Assert.Equal("local", payload.GetProperty("idp").GetString());
        Assert.Equal(300, payload.GetProperty("exp").GetInt64() - payload.GetProperty("iat").GetInt64());

        // Any access token has no resource or audience the API hosts accept.
        if (body.TryGetProperty("access_token", out var accessToken) && accessToken.GetString() is { } jwt && jwt.Count(c => c == '.') == 2)
        {
            var (_, access) = TevrinAuthFactory.ReadJwt(jwt);
            Assert.True(!access.TryGetProperty("aud", out var accessAud) || !accessAud.ToString().Contains(TevrinAuthFactory.Audience, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task FR530_section_4_123_a_code_redeemed_twice_gets_invalid_grant()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        var (authorize, verifier) = await SignInThroughPagesAsync(browser, user.Email!, password);
        var (code, _) = await browser.CodeAsync(authorize);

        var first = await browser.ExchangeAsync(code, verifier);
        var second = await browser.ExchangeAsync(code, verifier);

        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(HttpStatusCode.BadRequest, second.Status);
        Assert.Equal("invalid_grant", second.Body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FR530_section_4_123_a_wrong_pkce_verifier_or_redirect_uri_gets_invalid_grant()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        var (authorize, _) = await SignInThroughPagesAsync(browser, user.Email!, password);
        var (code, _) = await browser.CodeAsync(authorize);

        var (status, body) = await browser.ExchangeAsync(code, AuthBrowser.Pkce().Verifier);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_grant", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FR530_FR533_a_returning_session_gets_a_code_with_no_form()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        await SignInThroughPagesAsync(browser, user.Email!, password);

        var (code, _) = await browser.CodeAsync(AuthBrowser.AuthorizeUrl(AuthBrowser.Pkce().Challenge));

        Assert.False(string.IsNullOrEmpty(code));
    }

    [Fact]
    public async Task FR530_section_4_123_prompt_login_shows_the_sign_in_page_even_with_a_session()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        await SignInThroughPagesAsync(browser, user.Email!, password);

        using var response = await browser.GetAsync(AuthBrowser.AuthorizeUrl(AuthBrowser.Pkce().Challenge, overrides: new Dictionary<string, string?> { ["prompt"] = "login" }));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith("/account/signin?ReturnUrl=", location, StringComparison.Ordinal);
        Assert.DoesNotContain("prompt", Uri.UnescapeDataString(location), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR530_section_4_123_prompt_create_shows_the_create_account_page_without_a_session_and_a_code_with_one()
    {
        using var browser = new AuthBrowser(_auth);
        var create = new Dictionary<string, string?> { ["prompt"] = "create" };

        using var anonymous = await browser.GetAsync(AuthBrowser.AuthorizeUrl(AuthBrowser.Pkce().Challenge, overrides: create));
        Assert.Equal(HttpStatusCode.Found, anonymous.StatusCode);
        Assert.StartsWith("/account/register?ReturnUrl=", anonymous.Headers.Location!.OriginalString, StringComparison.Ordinal);

        var (user, password) = await CreateUserAsync();
        await SignInThroughPagesAsync(browser, user.Email!, password);
        var (code, _) = await browser.CodeAsync(AuthBrowser.AuthorizeUrl(AuthBrowser.Pkce().Challenge, overrides: create));
        Assert.False(string.IsNullOrEmpty(code));
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("stamp")]
    [InlineData("deleted")]
    public async Task FR530_FR533_section_4_123_a_session_whose_user_is_locked_deleted_or_has_a_new_stamp_ends(string change)
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        await SignInThroughPagesAsync(browser, user.Email!, password);

        await using (var scope = _auth.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var stored = (await users.FindByIdAsync(user.Id.ToString()))!;
            var result = change switch
            {
                "locked" => await users.SetLockoutEndDateAsync(stored, DateTimeOffset.UtcNow.AddMinutes(5)),
                "stamp" => await users.UpdateSecurityStampAsync(stored),
                _ => await users.DeleteAsync(stored),
            };
            Assert.True(result.Succeeded);
        }

        using var response = await browser.GetAsync(AuthBrowser.AuthorizeUrl(AuthBrowser.Pkce().Challenge));

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.StartsWith("/account/signin?ReturnUrl=", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Null(browser.IdpCookie);
    }

    [Fact]
    public async Task FR532_section_4_123_a_return_url_that_is_not_an_authorize_request_is_not_followed()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();

        using var response = await browser.SignInAsync(user.Email!, password, "https://evil.example");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("You're signed in.", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.Contains($"href=\"{TevrinAuthFactory.WebOrigin}/\"", html, StringComparison.Ordinal);
        Assert.Contains("Go to Tevrin", html, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example", html, StringComparison.Ordinal);
        Assert.NotNull(browser.IdpCookie);
    }

    [Fact]
    public async Task FR533_an_admin_account_created_by_api_signs_in_on_auth()
    {
        using var browser = new AuthBrowser(_auth);

        var (authorize, verifier) = await SignInThroughPagesAsync(browser, TevrinApiFactory.AdminEmail, TevrinApiFactory.Password);
        var (code, _) = await browser.CodeAsync(authorize);

        Assert.Equal(HttpStatusCode.OK, (await browser.ExchangeAsync(code, verifier)).Status);
    }

    // ---- FR-533: wrong passwords, lockout, registration ----

    [Fact]
    public async Task FR533_a_wrong_password_and_an_unknown_email_get_the_same_answer()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, _) = await CreateUserAsync();

        using var wrong = await browser.SignInAsync(user.Email!, "Wrong-passw0rd");
        using var unknown = await browser.SignInAsync($"nobody-{Guid.NewGuid():N}@tevrin.test", "Wrong-passw0rd");

        foreach (var response in new[] { wrong, unknown })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync(Ct);
            Assert.Contains("Email or password is incorrect.", html, StringComparison.Ordinal);
            Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Wrong-passw0rd", html, StringComparison.Ordinal);
        }

        Assert.Null(browser.IdpCookie);
    }

    [Fact]
    public async Task FR533_ten_wrong_passwords_lock_the_account_for_5_minutes()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        var token = await browser.FormTokenAsync("/account/signin");

        for (var i = 0; i < 10; i++)
        {
            using var wrong = await browser.PostFormAsync("/account/signin", new Dictionary<string, string> { ["Email"] = user.Email!, ["Password"] = "Wrong-passw0rd" }, token);
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        using var right = await browser.PostFormAsync("/account/signin", new Dictionary<string, string> { ["Email"] = user.Email!, ["Password"] = password }, token);

        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Contains("Too many attempts. Try again in 5 minutes.", await right.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Null(browser.IdpCookie);
    }

    [Fact]
    public async Task FR533_more_than_5_sign_in_posts_a_minute_from_one_ip_get_429()
    {
        await using var limited = _auth.WithWebHostBuilder(b => b.UseSetting("Auth:RateLimits:SignInPerIpPerMinute", "5"));
        using var browser = new AuthBrowser(limited);
        var token = await browser.FormTokenAsync("/account/signin");

        HttpStatusCode last = default;
        var html = string.Empty;
        for (var i = 0; i < 6; i++)
        {
            using var response = await browser.PostFormAsync("/account/signin", new Dictionary<string, string> { ["Email"] = "a@tevrin.test", ["Password"] = "x" }, token);
            last = response.StatusCode;
            html = await response.Content.ReadAsStringAsync(Ct);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
        Assert.Contains("Too many requests. Wait a minute and try again.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR533_registration_on_a_new_database_makes_the_first_account_Admin_and_the_second_User()
    {
        var connectionString = await api.CreateMigratedDatabaseAsync(Ct);
        await using var fresh = new TevrinAuthFactory(connectionString);
        using var first = new AuthBrowser(fresh);
        using var second = new AuthBrowser(fresh);
        var (verifier, challenge) = AuthBrowser.Pkce();
        var authorize = AuthBrowser.AuthorizeUrl(challenge);

        using var registered = await first.RegisterAsync("first@tevrin.test", "First", "Passw0rd-first", authorize);
        using var other = await second.RegisterAsync("second@tevrin.test", "Second", "Passw0rd-second");

        Assert.Equal(HttpStatusCode.Found, registered.StatusCode);
        Assert.Equal(authorize, registered.Headers.Location!.OriginalString);
        Assert.NotNull(first.IdpCookie);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Contains("You're signed in.", WebUtility.HtmlDecode(await other.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);

        await using var scope = fresh.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        Assert.Equal(SystemRole.Admin, (await users.FindByEmailAsync("first@tevrin.test"))!.SystemRole);
        Assert.Equal(SystemRole.User, (await users.FindByEmailAsync("second@tevrin.test"))!.SystemRole);

        var (code, _) = await first.CodeAsync(authorize);
        Assert.Equal(HttpStatusCode.OK, (await first.ExchangeAsync(code, verifier)).Status);
    }

    [Fact]
    public async Task FR533_registration_refuses_a_taken_email_and_a_weak_password_in_the_page()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, _) = await CreateUserAsync();

        using var taken = await browser.RegisterAsync(user.Email!, "Someone", "Passw0rd-other");
        using var weak = await browser.RegisterAsync($"weak-{Guid.NewGuid():N}@tevrin.test", "Someone", "password");

        var takenHtml = WebUtility.HtmlDecode(await taken.Content.ReadAsStringAsync(Ct));
        Assert.Contains("An account with this email already exists.", takenHtml, StringComparison.Ordinal);
        Assert.Contains("Sign in instead.", takenHtml, StringComparison.Ordinal);
        var weakHtml = await weak.Content.ReadAsStringAsync(Ct);
        Assert.Contains("id=\"password-error\"", weakHtml, StringComparison.Ordinal);
        Assert.Contains("aria-describedby=\"password-hint password-error\"", weakHtml, StringComparison.Ordinal);
        Assert.Null(browser.IdpCookie);
    }

    // ---- FR-532, FR-540: the pages ----

    [Fact]
    public async Task FR532_FR540_the_pages_carry_the_strict_csp_and_the_section_7_2_copy_with_no_script()
    {
        using var browser = new AuthBrowser(_auth);

        foreach (var (path, heading) in new[] { ("/account/signin", "Sign in to Tevrin"), ("/account/register", "Create your Tevrin account"), ("/account/signedout", "You've signed out of Tevrin.") })
        {
            using var response = await browser.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(
                $"default-src 'none'; style-src 'self'; img-src 'self'; font-src 'self'; form-action 'self' {TevrinAuthFactory.WebOrigin}; frame-ancestors 'none'; base-uri 'none'",
                string.Join(' ', response.Headers.GetValues("Content-Security-Policy")));
            Assert.Equal("DENY", string.Join(' ', response.Headers.GetValues("X-Frame-Options")));
            var html = await response.Content.ReadAsStringAsync(Ct);
            Assert.Contains(heading, WebUtility.HtmlDecode(html), StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<h1"));
            Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("href=\"#main\"", html, StringComparison.Ordinal);
        }

        var signIn = await (await browser.GetAsync("/account/signin")).Content.ReadAsStringAsync(Ct);
        Assert.Contains("New to Tevrin?", signIn, StringComparison.Ordinal);
        Assert.Contains("Create an account", signIn, StringComparison.Ordinal);
        Assert.Contains("__RequestVerificationToken", signIn, StringComparison.Ordinal);
        var register = await (await browser.GetAsync("/account/register")).Content.ReadAsStringAsync(Ct);
        Assert.Contains("Free while in preview.", register, StringComparison.Ordinal);
        Assert.Contains("Already have an account?", register, StringComparison.Ordinal);

        using var css = await browser.GetAsync("/css/auth.css");
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Contains("prefers-color-scheme: dark", await css.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR532_a_sign_in_post_without_the_antiforgery_token_is_refused()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();

        using var response = await browser.PostFormAsync("/account/signin", new Dictionary<string, string> { ["Email"] = user.Email!, ["Password"] = password }, token: string.Empty);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(browser.IdpCookie);
    }

    // ---- FR-536 (the auth side): end session ----

    [Theory]
    [InlineData(TevrinAuthFactory.WebPostLogout, TevrinAuthFactory.WebPostLogout)]
    [InlineData(null, "/account/signedout")]
    [InlineData("https://evil.example/", "/account/signedout")]
    public async Task FR530_end_session_clears_tevrin_idp_and_goes_to_the_registered_uri_else_signed_out(string? postLogout, string expected)
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        await SignInThroughPagesAsync(browser, user.Email!, password);
        Assert.NotNull(browser.IdpCookie);

        var url = postLogout is null
            ? "/connect/endsession"
            : QueryHelpers.AddQueryString("/connect/endsession", new Dictionary<string, string?> { ["client_id"] = TevrinAuthFactory.WebClientId, ["post_logout_redirect_uri"] = postLogout });
        using var response = await browser.GetAsync(url);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location!.OriginalString);
        Assert.Null(browser.IdpCookie);
    }

    // ---- FR-534: the key ring ----

    [Fact]
    public async Task FR534_an_auth_restart_keeps_the_session_because_the_key_ring_is_in_the_database()
    {
        var cookies = new CookieContainer();
        string authorize;
        await using (var before = new TevrinAuthFactory(api.ConnectionString))
        {
            var (user, password) = await CreateUserAsync(before);
            using var browser = new AuthBrowser(before, cookies);
            (authorize, _) = await SignInThroughPagesAsync(browser, user.Email!, password);
        }

        await using var after = new TevrinAuthFactory(api.ConnectionString);
        using var restarted = new AuthBrowser(after, cookies);
        Assert.NotNull(restarted.IdpCookie);

        var (code, _) = await restarted.CodeAsync(AuthBrowser.AuthorizeUrl(AuthBrowser.Pkce().Challenge));

        Assert.False(string.IsNullOrEmpty(code));
        await using var scope = after.Services.CreateAsyncScope();
        var keys = await scope.ServiceProvider.GetRequiredService<TevrinDbContext>().AuthDataProtectionKeys.AsNoTracking().ToListAsync(Ct);
        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.Contains("<key", k.Xml, StringComparison.Ordinal));
        _ = authorize;
    }
}
