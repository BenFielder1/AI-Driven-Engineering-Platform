using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tevrin.Api.Auth;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-535, FR-537, FR-538, FR-539 (1.0.0, M109): <c>api</c> as the OpenID Connect client <c>tevrin-web</c> of the auth
/// host, with both hosts on one database. The sign-in redirect, the callback (success, a forged state, a locked account),
/// the start routes without a binding, the link completion's refusals and the testing seam's start-up refusal. M110 adds the
/// full cross-host browser flows of FR-539.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ApiWebClientTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;
    private WebApplicationFactory<Program> _web = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        _web = api.WithWebHostBuilder(b =>
        {
            b.UseSetting(WebSignInRules.IssuerKey, TevrinAuthFactory.Issuer);
            b.UseSetting(WebSignInRules.ClientSecretKey, TevrinAuthFactory.WebClientSecret);
            b.UseSetting("App:PublicBaseUrl", TevrinAuthFactory.WebOrigin);
            // The back channel (discovery, keys, token) goes to the auth host's test server.
            b.ConfigureTestServices(services => services.AddHttpClient(WebSignIn.BackchannelClientName)
                .ConfigurePrimaryHttpMessageHandler(() => _auth.Server.CreateHandler()));
        });
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _web.DisposeAsync();
        await _auth.DisposeAsync();
    }

    private async Task<AppUser> CreateUserAsync()
    {
        await using var scope = _auth.Services.CreateAsyncScope();
        var email = $"client-{Guid.NewGuid():N}@tevrin.test";
        var user = new AppUser { Email = email, UserName = email, Name = "Client User" };
        Assert.True((await scope.ServiceProvider.GetRequiredService<TevrinAccounts>().CreateAsync(user, TevrinApiFactory.Password, Ct)).Succeeded);
        return user;
    }

    private static async Task<Uri> StartAsync(ApiSession session, string query)
    {
        using var response = await session.Client.GetAsync(new Uri("/api/auth/signin?" + query, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!;
    }

    /// <summary>Signs in on the auth host's page and runs the authorization request to the code.</summary>
    private async Task<(string Code, string State)> CodeAsync(Uri authorize, AppUser user)
    {
        using var browser = new AuthBrowser(_auth);
        // §4.123: the page follows its ReturnUrl only for an authorize request; without one it shows "You're signed in".
        using (var signedIn = await browser.SignInAsync(user.Email!, TevrinApiFactory.Password, authorize.PathAndQuery))
        {
            Assert.Equal(HttpStatusCode.Found, signedIn.StatusCode);
        }

        return await browser.CodeAsync(authorize.PathAndQuery);
    }

    private static async Task<HttpResponseMessage> CallbackAsync(ApiSession session, string code, string state) =>
        await session.Client.GetAsync(new Uri($"{WebSignInRules.CallbackPath}?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(state)}", UriKind.Relative), Ct);

    [Fact]
    public async Task FR535_signin_redirects_to_the_authorize_endpoint_with_PKCE_state_nonce_and_the_configured_redirect_uri()
    {
        using var session = new ApiSession(_web);

        using var response = await session.Client.GetAsync(new Uri("/api/auth/signin?returnUrl=%2Fbuild%2F42&prompt=create", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.Equal(TevrinAuthFactory.Issuer + "connect/authorize", location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal(
            (TevrinAuthFactory.WebClientId, TevrinAuthFactory.WebCallback, "code", "query", "S256", "create"),
            (query["client_id"].ToString(), query["redirect_uri"].ToString(), query["response_type"].ToString(),
                query["response_mode"].ToString(), query["code_challenge_method"].ToString(), query["prompt"].ToString()));
        Assert.Equal(["email", "openid", "profile"], query["scope"].ToString().Split(' ').Order(StringComparer.Ordinal));
        Assert.Equal(43, query["code_challenge"].ToString().Length);
        Assert.False(string.IsNullOrEmpty(query["state"].ToString()));
        Assert.False(string.IsNullOrEmpty(query["nonce"].ToString()));
        Assert.False(query.ContainsKey("client_secret"));

        var cookies = response.Headers.GetValues("Set-Cookie").Where(c => c.StartsWith(".AspNetCore.", StringComparison.Ordinal)).ToList();
        Assert.Contains(cookies, c => c.StartsWith(".AspNetCore.Correlation.", StringComparison.Ordinal));
        Assert.Contains(cookies, c => c.StartsWith(".AspNetCore.OpenIdConnect.Nonce.", StringComparison.Ordinal));
        Assert.All(cookies, c =>
        {
            Assert.Contains("path=/api/auth", c, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", c, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", c, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task FR535_signin_without_prompt_sends_none_and_a_bad_prompt_is_ignored()
    {
        using var session = new ApiSession(_web);

        var plain = QueryHelpers.ParseQuery((await StartAsync(session, "returnUrl=%2Fhome")).Query);
        var other = QueryHelpers.ParseQuery((await StartAsync(session, "prompt=login")).Query);

        Assert.False(plain.ContainsKey("prompt"));
        Assert.False(other.ContainsKey("prompt"));
    }

    [Fact]
    public async Task FR535_the_callback_signs_in_reissues_the_XSRF_token_and_returns_to_the_page()
    {
        var user = await CreateUserAsync();
        using var session = new ApiSession(_web);
        var authorize = await StartAsync(session, "returnUrl=" + Uri.EscapeDataString("/build/42?tab=gates"));
        var (code, state) = await CodeAsync(authorize, user);

        using var callback = await CallbackAsync(session, code, state);

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/build/42?tab=gates", callback.Headers.Location?.OriginalString);
        var setCookies = callback.Headers.GetValues("Set-Cookie").ToList();
        Assert.Contains(setCookies, c => c.StartsWith("tevrin.auth=", StringComparison.Ordinal));
        Assert.Contains(setCookies, c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
        using var me = await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Contains(user.Email!, await me.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.DoesNotContain(api.Logs.Entries, e => e.AllText.Contains(code, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("/login")]
    [InlineData("/api/auth/me")]
    public async Task FR535_a_return_url_off_site_or_to_sign_in_or_the_api_lands_on_home(string returnUrl)
    {
        var user = await CreateUserAsync();
        using var session = new ApiSession(_web);
        var (code, state) = await CodeAsync(await StartAsync(session, "returnUrl=" + Uri.EscapeDataString(returnUrl)), user);

        using var callback = await CallbackAsync(session, code, state);

        Assert.Equal(ReturnUrls.Default, callback.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task FR535_a_forged_state_goes_to_SIGN_IN_FAILED_and_signs_nobody_in()
    {
        using var session = new ApiSession(_web);
        await StartAsync(session, "returnUrl=%2Fhome");

        using var callback = await CallbackAsync(session, "forged-code", "forged-state");

        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal(WebSignInRules.FailureUrl, callback.Headers.Location?.OriginalString);
        Assert.Equal("/login?error=SIGN_IN_FAILED", WebSignInRules.FailureUrl);
        using var me = await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task FR535_a_state_from_another_browser_goes_to_SIGN_IN_FAILED()
    {
        var user = await CreateUserAsync();
        using var victim = new ApiSession(_web);
        var (code, state) = await CodeAsync(await StartAsync(victim, "returnUrl=%2Fhome"), user);
        using var attacker = new ApiSession(_web);

        using var callback = await CallbackAsync(attacker, code, state);

        Assert.Equal(WebSignInRules.FailureUrl, callback.Headers.Location?.OriginalString);
        using var me = await attacker.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task FR535_a_locked_out_account_goes_to_SIGN_IN_FAILED()
    {
        var user = await CreateUserAsync();
        using var session = new ApiSession(_web);
        var (code, state) = await CodeAsync(await StartAsync(session, "returnUrl=%2Fhome"), user);
        await using (var scope = _web.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var stored = await users.FindByIdAsync(user.Id.ToString());
            Assert.True((await users.SetLockoutEndDateAsync(stored!, DateTimeOffset.UtcNow.AddMinutes(5))).Succeeded);
        }

        using var callback = await CallbackAsync(session, code, state);

        Assert.Equal(WebSignInRules.FailureUrl, callback.Headers.Location?.OriginalString);
        using var me = await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task FR535_a_callback_without_the_nonce_cookie_goes_to_SIGN_IN_FAILED()
    {
        var user = await CreateUserAsync();
        using var session = new ApiSession(_web);
        var (code, state) = await CodeAsync(await StartAsync(session, "returnUrl=%2Fhome"), user);
        var nonces = session.Cookies.Container.GetCookies(new Uri("https://localhost/api/auth/oidc/callback"))
            .Where(c => c.Name.StartsWith(".AspNetCore.OpenIdConnect.Nonce.", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(nonces);
        nonces.ForEach(c => c.Expired = true);

        using var callback = await CallbackAsync(session, code, state);

        Assert.Equal(WebSignInRules.FailureUrl, callback.Headers.Location?.OriginalString);
        using var me = await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task FR535_an_account_deleted_between_authorize_and_callback_goes_to_SIGN_IN_FAILED()
    {
        var user = await CreateUserAsync();
        using var session = new ApiSession(_web);
        var (code, state) = await CodeAsync(await StartAsync(session, "returnUrl=%2Fhome"), user);
        await using (var scope = _web.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.True((await users.DeleteAsync((await users.FindByIdAsync(user.Id.ToString()))!)).Succeeded);
        }

        using var callback = await CallbackAsync(session, code, state);

        Assert.Equal(WebSignInRules.FailureUrl, callback.Headers.Location?.OriginalString);
        using var me = await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/gitlab/start?mode=signin&returnUrl=%2Fprojects")]
    [InlineData("/api/auth/bitbucket/start?mode=signin&returnUrl=%2Fprojects")]
    public async Task FR538_a_signed_out_git_host_sign_in_without_a_binding_starts_on_the_auth_host(string path)
    {
        using var session = new ApiSession(api);

        using var response = await session.Client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(WebSignInRules.SignInUrl("/projects"), response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("/api/auth/gitlab/start?mode=signin&idpBinding=not-a-hash")]
    [InlineData("/api/auth/bitbucket/start?mode=signin&idpBinding=ABCDEF")]
    [InlineData("/api/auth/gitlab/start?mode=connect&idpBinding=0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task FR537_a_malformed_binding_or_one_outside_sign_in_is_400_VALIDATION(string path)
    {
        using var session = new ApiSession(api);

        using var response = await session.Client.GetAsync(new Uri(path, UriKind.Relative), Ct);

        await Problems.AssertAsync(response, HttpStatusCode.BadRequest, "VALIDATION");
    }

    [Theory]
    [InlineData("github", null)]
    [InlineData("gitlab", "not-a-ticket")]
    [InlineData("bitbucket", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task FR537_link_completion_without_a_confirmed_ticket_and_a_pending_link_fails(string host, string? ticket)
    {
        using var session = new ApiSession(api);

        using var response = await session.Client.GetAsync(
            new Uri($"/api/auth/{host}/link/complete" + (ticket is null ? string.Empty : "?ticket=" + ticket), UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(WebSignInRules.FailureUrl, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task FR537_a_confirmed_ticket_without_this_browsers_pending_link_fails()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var ticket = await IdpTickets.CreateAsync(api, SignInTicketPurposes.Link, owner.User!.Id, SignInTicketRules.BitbucketIdp, "{uuid}", confirm: true);
        using var stranger = new ApiSession(api);

        Assert.Equal(WebSignInRules.FailureUrl, await IdpTickets.CompleteLinkAsync(stranger, "bitbucket", ticket));
    }

    [Fact]
    public async Task FR539_with_the_seam_on_outside_development_and_testing_the_api_does_not_start()
    {
        static bool IsRefusal(CapturedLog e) =>
            e.Category == "Tevrin.Api.Configuration" && e.Level >= LogLevel.Error
            && e.Message.Contains(TestingSignIn.E2EModeKey, StringComparison.Ordinal);
        var before = api.Logs.Entries.Count(IsRefusal);
        await using var production = api.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting(TestingSignIn.E2EModeKey, "true");
            b.UseSetting(WebSignInRules.IssuerKey, TevrinAuthFactory.Issuer);
            b.UseSetting(WebSignInRules.ClientSecretKey, TevrinAuthFactory.WebClientSecret);
        });

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var client = production.CreateClient();
            using var response = await client.PostAsync(new Uri(TestingSignIn.Route, UriKind.Relative), null, Ct);
        });

        var refusal = Assert.Single(api.Logs.Entries.Where(IsRefusal).Skip(before));
        Assert.Equal(TestingSignIn.RefusalMessage, refusal.Message);
    }
}
