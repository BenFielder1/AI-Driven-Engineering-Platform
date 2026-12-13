using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.WebUtilities;
using Tevrin.Auth.Configuration;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-530–FR-534 (1.0.0, M108): a browser on the auth host: keeps cookies (in a <see cref="CookieContainer"/> that a
/// second factory can share, for the restart test), never follows redirects, and speaks HTTPS so the Secure
/// <c>tevrin.idp</c> cookie is sent. Builds authorization requests with PKCE and posts the sign-in forms with their
/// antiforgery token.
/// </summary>
public sealed partial class AuthBrowser : IDisposable
{
    public static readonly Uri BaseAddress = new("https://localhost/");

    public AuthBrowser(WebApplicationFactory<AuthServerOptions> factory, CookieContainer? cookies = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        Cookies = cookies ?? new CookieContainer();
        Client = factory.CreateDefaultClient(BaseAddress, new CookieContainerHandler(Cookies));
    }

    public CookieContainer Cookies { get; }

    public HttpClient Client { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The <c>tevrin.idp</c> cookie, if the browser holds one.</summary>
    public Cookie? IdpCookie => Cookies.GetCookies(BaseAddress).FirstOrDefault(c => c.Name == "tevrin.idp");

    /// <summary>A PKCE pair (RFC 7636): a verifier and its S256 challenge.</summary>
    public static (string Verifier, string Challenge) Pkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    /// <summary>An authorization request as <c>api</c> will send it (§4.123), with optional overrides (a <c>null</c>
    /// value drops the parameter).</summary>
    public static string AuthorizeUrl(string challenge, string state = "state-1", string nonce = "nonce-1", IDictionary<string, string?>? overrides = null)
    {
        var parameters = new Dictionary<string, string?>
        {
            ["client_id"] = TevrinAuthFactory.WebClientId,
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["redirect_uri"] = TevrinAuthFactory.WebCallback,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
        };
        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            parameters[key] = value;
        }

        return QueryHelpers.AddQueryString("/connect/authorize", parameters.Where(p => p.Value is not null));
    }

    public Task<HttpResponseMessage> GetAsync(string url) => Client.GetAsync(new Uri(url, UriKind.RelativeOrAbsolute), Ct);

    /// <summary>The page's antiforgery token (the hidden <c>__RequestVerificationToken</c>); the cookie is kept.</summary>
    public async Task<string> FormTokenAsync(string pageUrl)
    {
        using var response = await GetAsync(pageUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync(Ct);
        var match = TokenInput().Match(html);
        Assert.True(match.Success, "The page has no antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups["value"].Value);
    }

    /// <summary>Posts a form to <paramref name="pageUrl"/> with its antiforgery token (unless <paramref name="token"/>
    /// is empty).</summary>
    public async Task<HttpResponseMessage> PostFormAsync(string pageUrl, IDictionary<string, string> fields, string? token = null)
    {
        token ??= await FormTokenAsync(pageUrl);
        var form = new Dictionary<string, string>(fields);
        if (token.Length > 0)
        {
            form["__RequestVerificationToken"] = token;
        }

        using var content = new FormUrlEncodedContent(form);
        return await Client.PostAsync(new Uri(pageUrl, UriKind.Relative), content, Ct);
    }

    /// <summary>Signs in through <c>/account/signin</c> for <paramref name="returnUrl"/>.</summary>
    public Task<HttpResponseMessage> SignInAsync(string email, string password, string? returnUrl = null) =>
        PostFormAsync(PageUrl("/account/signin", returnUrl), new Dictionary<string, string> { ["Email"] = email, ["Password"] = password });

    /// <summary>Creates an account through <c>/account/register</c> for <paramref name="returnUrl"/>.</summary>
    public Task<HttpResponseMessage> RegisterAsync(string email, string name, string password, string? returnUrl = null) =>
        PostFormAsync(PageUrl("/account/register", returnUrl), new Dictionary<string, string> { ["Email"] = email, ["Name"] = name, ["Password"] = password });

    public static string PageUrl(string path, string? returnUrl) =>
        returnUrl is null ? path : path + "?ReturnUrl=" + Uri.EscapeDataString(returnUrl);

    /// <summary>Runs the flow from the authorization request to the code with the browser's session (no form).</summary>
    public async Task<(string Code, string State)> CodeAsync(string authorizeUrl)
    {
        using var response = await GetAsync(authorizeUrl);
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(TevrinAuthFactory.WebCallback + "?", location.OriginalString, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.False(query.ContainsKey("error"), query.TryGetValue("error_description", out var d) ? d.ToString() : "error");
        return (query["code"].ToString(), query["state"].ToString());
    }

    /// <summary><c>api</c>'s code exchange: the code, the PKCE verifier and the web client's secret (HTTP Basic).</summary>
    public async Task<(HttpStatusCode Status, JsonElement Body)> ExchangeAsync(string code, string verifier, string? redirectUri = TevrinAuthFactory.WebCallback)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
        };
        if (redirectUri is not null)
        {
            form["redirect_uri"] = redirectUri;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/connect/token", UriKind.Relative)) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{TevrinAuthFactory.WebClientId}:{TevrinAuthFactory.WebClientSecret}")));
        using var response = await Client.SendAsync(request, Ct);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, doc.RootElement.Clone());
    }

    public void Dispose() => Client.Dispose();

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("""name="__RequestVerificationToken" type="hidden" value="(?<value>[^"]+)"|type="hidden" name="__RequestVerificationToken" value="(?<value>[^"]+)"|name="__RequestVerificationToken"[^>]*value="(?<value>[^"]+)""")]
    private static partial Regex TokenInput();
}
