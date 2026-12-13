using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tevrin.Api.Auth;
using Tevrin.Api.Features.Auth;
using Tevrin.Domain.Access;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.IntegrationTests.Auth;

/// <summary>
/// FR-1 sign out and me, §6 auth rows, §8 NFR-SEC cookie settings and logging. FR-538 (1.0.0, M109): registration and
/// sign-in moved to <c>auth</c>; <c>/api/auth/login</c> and <c>/api/auth/register</c> are gone, and these tests sign in
/// through the testing seam (FR-539). M110's cross-host tests cover registration, passwords and lockout end to end.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AuthEndpointsTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/register")]
    public async Task FR538_the_old_login_and_register_routes_are_gone(string path)
    {
        using var session = new ApiSession(factory) { SendXsrfHeader = false };

        var response = await session.Client.PostAsJsonAsync(path, new { email = ApiSession.NewEmail(), name = "Old", password = TevrinApiFactory.Password }, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [Fact]
    public async Task FR539_the_seam_signs_in_a_new_account_and_me_returns_it()
    {
        using var session = new ApiSession(factory);
        var email = ApiSession.NewEmail("a");

        var response = await session.Client.PostAsJsonAsync(TestingSignIn.Route, new { email, name = "Ada", password = TevrinApiFactory.Password }, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains("\"systemRole\":\"user\"", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var me = await session.Client.GetFromJsonAsync<UserDto>("/api/auth/me", ApiSession.Json, Ct);
        Assert.Equal((email, "Ada", SystemRole.User, false), (me!.Email, me.Name, me.SystemRole, me.GithubLinked));

        using var again = new ApiSession(factory);
        Assert.Equal(HttpStatusCode.OK, (await again.Client.PostAsJsonAsync(TestingSignIn.Route, new { email }, Ct)).StatusCode);
    }

    [Fact]
    public async Task FR536_logout_ends_the_session_and_returns_the_auth_hosts_end_session_url()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        var response = await session.Client.PostAsync(new Uri("/api/auth/logout", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LogoutResponse>(ApiSession.Json, Ct);
        Assert.Equal(EndSessionUrl(), body!.EndSessionUrl);
        Assert.Contains("/connect/endsession?client_id=tevrin-web&post_logout_redirect_uri=", body.EndSessionUrl, StringComparison.Ordinal);
        var me = await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);
        await Problems.AssertAsync(me, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task FR536_logout_when_anonymous_still_returns_the_end_session_url()
    {
        using var session = new ApiSession(factory);

        var response = await session.Client.PostAsync(new Uri("/api/auth/logout", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(EndSessionUrl(), (await response.Content.ReadFromJsonAsync<LogoutResponse>(ApiSession.Json, Ct))!.EndSessionUrl);
    }

    [Fact]
    public async Task FR1_Me_when_anonymous_returns_401_UNAUTHENTICATED_without_redirect()
    {
        using var session = new ApiSession(factory);

        var response = await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task NFR_SEC_Auth_cookie_is_HttpOnly_Secure_SameSite_Lax_and_persistent()
    {
        using var session = new ApiSession(factory);

        var response = await session.Client.PostAsJsonAsync(TestingSignIn.Route, new { email = ApiSession.NewEmail(), name = "Cookie" }, Ct);

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("tevrin.auth=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Providers_reports_github_disabled_when_not_configured()
    {
        using var session = new ApiSession(factory);

        var providers = await session.Client.GetFromJsonAsync<AuthProvidersDto>("/api/auth/providers", ApiSession.Json, Ct);

        Assert.False(providers?.Github);
        Assert.Equal(Tevrin.Domain.GitHub.GitHubSignInMode.None, providers?.GithubMode);
    }

    [Fact]
    public async Task NFR_SEC_Passwords_are_never_logged()
    {
        const string password = "Unl0ggable-secret-pw";

        using (await ApiSession.RegisterAsync(factory, ApiSession.NewEmail("nolog"), password))
        {
        }

        Assert.DoesNotContain(factory.Logs.Entries, e => e.AllText.Contains(password, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NFR_OBS_Logs_written_for_a_signed_in_user_carry_the_user_id()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        await session.Client.PostAsJsonAsync("/api/me/tokens", new { name = "scope-check" }, Ct);

        var userId = session.User!.Id;
        Assert.Contains(factory.Logs.Entries, e =>
            e.Message.StartsWith("API token", StringComparison.Ordinal)
            && e.Scopes.Any(s => s.Key == "UserId" && Equals(s.Value, userId)));
    }

    [Fact]
    public async Task S6_Wrong_method_returns_405_with_VALIDATION()
    {
        using var session = new ApiSession(factory);

        var response = await session.Client.PutAsync(new Uri("/api/auth/logout", UriKind.Relative), null, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.MethodNotAllowed, "VALIDATION");
    }

    [Fact]
    public async Task S6_Non_json_body_returns_415_with_VALIDATION()
    {
        using var session = new ApiSession(factory);
        using var content = new StringContent("token=a", System.Text.Encoding.UTF8, "text/plain");

        var response = await session.Client.PostAsync(new Uri("/api/auth/verify-email/confirm", UriKind.Relative), content, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.UnsupportedMediaType, "VALIDATION");
    }

    [Fact]
    public async Task S6_Unknown_route_returns_404_NOT_FOUND_problem()
    {
        using var session = new ApiSession(factory);

        var response = await session.Client.GetAsync(new Uri("/api/does-not-exist", UriKind.Relative), Ct);

        await Problems.AssertAsync(response, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    /// <summary>FR-536: <c>{Auth:Issuer}connect/endsession?client_id=tevrin-web&amp;post_logout_redirect_uri={App:PublicBaseUrl}/</c>.</summary>
    private string EndSessionUrl()
    {
        var web = factory.Services.GetRequiredService<WebSignInSettings>();
        var app = factory.Services.GetRequiredService<IOptions<AppOptions>>().Value;
        return WebSignInUrls.EndSession(web.Issuer, WebSignInRules.DefaultClientId, WebSignInUrls.WebHome(app.PublicBaseUrl));
    }
}
