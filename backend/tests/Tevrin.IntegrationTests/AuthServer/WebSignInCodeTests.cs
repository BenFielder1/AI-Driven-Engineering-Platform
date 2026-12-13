using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-539 (1.0.0, M110): the code exchange's refusals not covered by <see cref="WebSignInTests"/> (which has the reused
/// code, the wrong PKCE verifier, the unregistered <c>redirect_uri</c> at authorize and a developer app's authorize
/// request): a <c>redirect_uri</c> at the token endpoint that differs from the authorize request's, a missing PKCE
/// verifier, and a developer app redeeming a web code. None gives an identity token, and the developer app's attempt doesn't
/// spend the code.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WebSignInCodeTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _auth.DisposeAsync();

    /// <summary>A signed-in browser on the auth host and a fresh code for <c>tevrin-web</c> with its PKCE verifier.</summary>
    private async Task<(AuthBrowser Browser, string Code, string Verifier)> CodeAsync()
    {
        string email;
        await using (var scope = _auth.Services.CreateAsyncScope())
        {
            email = $"code-{Guid.NewGuid():N}@tevrin.test";
            var user = new AppUser { Email = email, UserName = email, Name = "Code User" };
            Assert.True((await scope.ServiceProvider.GetRequiredService<TevrinAccounts>().CreateAsync(user, TevrinApiFactory.Password, Ct)).Succeeded);
        }

        var browser = new AuthBrowser(_auth);
        var (verifier, challenge) = AuthBrowser.Pkce();
        var authorize = AuthBrowser.AuthorizeUrl(challenge);
        using (var signedIn = await browser.SignInAsync(email, TevrinApiFactory.Password, authorize))
        {
            Assert.Equal(HttpStatusCode.Found, signedIn.StatusCode);
        }

        var (code, _) = await browser.CodeAsync(authorize);
        return (browser, code, verifier);
    }

    /// <summary>A token request with exactly <paramref name="form"/>, authenticated as <paramref name="clientId"/>.</summary>
    private static async Task<(HttpStatusCode Status, JsonElement Body)> TokenAsync(
        AuthBrowser browser, IDictionary<string, string> form, string clientId = TevrinAuthFactory.WebClientId, string secret = TevrinAuthFactory.WebClientSecret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/connect/token", UriKind.Relative)) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(secret)}")));
        using var response = await browser.Client.SendAsync(request, Ct);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, doc.RootElement.Clone());
    }

    [Theory]
    [InlineData("https://web.tevrin.test/api/auth/oidc/other")]
    [InlineData("https://evil.example/api/auth/oidc/callback")]
    public async Task FR539_a_code_exchange_with_another_redirect_uri_gets_invalid_grant(string redirectUri)
    {
        var (browser, code, verifier) = await CodeAsync();
        using var disposeBrowser = browser;

        var (status, body) = await browser.ExchangeAsync(code, verifier, redirectUri);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_grant", body.GetProperty("error").GetString());
        Assert.False(body.TryGetProperty("id_token", out _));
    }

    [Fact]
    public async Task FR539_a_code_exchange_without_the_PKCE_verifier_is_refused()
    {
        var (browser, code, _) = await CodeAsync();
        using var disposeBrowser = browser;

        var (status, body) = await TokenAsync(browser, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = TevrinAuthFactory.WebCallback,
        });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.True(body.GetProperty("error").GetString() is "invalid_request" or "invalid_grant", body.ToString());
        Assert.False(body.TryGetProperty("id_token", out _));
    }

    [Fact]
    public async Task FR539_a_developer_app_redeeming_a_web_code_gets_unauthorized_client_and_the_code_still_works_for_the_web()
    {
        var (appClientId, appSecret) = await _auth.CreateClientAsync([], Ct);
        var (browser, code, verifier) = await CodeAsync();
        using var disposeBrowser = browser;

        var (status, body) = await TokenAsync(browser, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = TevrinAuthFactory.WebCallback,
        }, appClientId, appSecret);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("unauthorized_client", body.GetProperty("error").GetString());
        Assert.False(body.TryGetProperty("id_token", out _));
        var (webStatus, webBody) = await browser.ExchangeAsync(code, verifier);
        Assert.Equal(HttpStatusCode.OK, webStatus);
        Assert.True(webBody.TryGetProperty("id_token", out _));
    }
}
