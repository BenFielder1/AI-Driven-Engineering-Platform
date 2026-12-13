using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Auth;
using Tevrin.Api.Features.Auth;
using Tevrin.Auth.Configuration;
using Tevrin.Infrastructure;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>Where a <see cref="CrossHostBrowser"/> ended up: the page it got (<see cref="Status"/> 200, 400, 429…), or, when
/// the next hop leaves the two hosts' server side (a web app page, a Git host) or a stop rule matched, that URL with the
/// redirect's status. <see cref="Visited"/> lists every URL requested, in order.</summary>
public sealed record Landing(Uri Url, HttpStatusCode Status, string Html, IReadOnlyList<Uri> Visited)
{
    /// <summary>On a page of the auth host at <paramref name="path"/>.</summary>
    public bool IsAuthPage(string path) => Url.Host == CrossHostBrowser.AuthOrigin.Host && Url.AbsolutePath == path;

    /// <summary>At the web app's <paramref name="pathAndQuery"/> (a page the SPA renders).</summary>
    public bool IsWebPage(string pathAndQuery) => Url.Host == CrossHostBrowser.WebOrigin.Host && Url.PathAndQuery == pathAndQuery;

    /// <summary>Whether any auth host page under <c>/account</c> (a form) was requested on the way.</summary>
    public bool ShowedAccountPage(string path) =>
        Visited.Any(u => u.Host == CrossHostBrowser.AuthOrigin.Host && u.AbsolutePath == path);

    public string Text => WebUtility.HtmlDecode(Html);
}

/// <summary>
/// FR-539 (1.0.0, M110): one browser across <c>api</c> (the web origin, <see cref="TevrinAuthFactory.WebOrigin"/>) and
/// <c>auth</c> (<see cref="TevrinAuthFactory.Issuer"/>), as in production: one cookie jar, each request sent to the host its
/// origin names, and redirects followed across both until the browser reaches a page, a web app route (which the SPA
/// would render), or another site (a Git host's authorize page). Posts the auth pages' forms with their hidden fields
/// (the antiforgery token, the ticket). Speaks HTTPS, so Secure cookies round-trip. No real network: both hosts are test
/// servers.
/// </summary>
public sealed partial class CrossHostBrowser : IDisposable
{
    public static readonly Uri WebOrigin = new(TevrinAuthFactory.WebOrigin + "/");
    public static readonly Uri AuthOrigin = new(TevrinAuthFactory.Issuer);

    private const int MaxHops = 20;

    private readonly HttpClient _web;
    private readonly HttpClient _auth;

    public CrossHostBrowser(WebApplicationFactory<Program> web, WebApplicationFactory<AuthServerOptions> auth, CookieContainer? cookies = null)
    {
        ArgumentNullException.ThrowIfNull(web);
        ArgumentNullException.ThrowIfNull(auth);
        Cookies = cookies ?? new CookieContainer();
        _web = web.CreateDefaultClient(WebOrigin, new CookieContainerHandler(Cookies));
        _auth = auth.CreateDefaultClient(AuthOrigin, new CookieContainerHandler(Cookies));
    }

    public CookieContainer Cookies { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// <c>api</c> configured as the OIDC client of <paramref name="auth"/> (as in <see cref="ApiWebClientTests"/>): its
    /// issuer, the web client's secret, the web origin, and the back channel (discovery, keys, token) to the auth test
    /// server. With <paramref name="connectionString"/>, on that database instead of the shared one.
    /// </summary>
    public static WebApplicationFactory<Program> WebClientOf(
        WebApplicationFactory<Program> api, TevrinAuthFactory auth, string? connectionString = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(auth);
        return api.WithWebHostBuilder(b =>
        {
            if (connectionString is not null)
            {
                b.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
            }

            b.UseSetting(WebSignInRules.IssuerKey, TevrinAuthFactory.Issuer);
            b.UseSetting(WebSignInRules.ClientSecretKey, TevrinAuthFactory.WebClientSecret);
            b.UseSetting("App:PublicBaseUrl", TevrinAuthFactory.WebOrigin);
            b.ConfigureTestServices(services => services.AddHttpClient(WebSignIn.BackchannelClientName)
                .ConfigurePrimaryHttpMessageHandler(() => auth.Server.CreateHandler()));
        });
    }

    /// <summary>A cookie of the web origin (<c>tevrin.auth</c>, <c>XSRF-TOKEN</c>…) sent to <paramref name="path"/>.</summary>
    public Cookie? WebCookie(string name, string path = "/") => Find(WebOrigin, name, path);

    /// <summary>A cookie of the auth host (<c>tevrin.idp</c>, or <c>tevrin.idp.bind</c> on <c>/account/external</c>).</summary>
    public Cookie? AuthCookie(string name, string path = "/") => Find(AuthOrigin, name, path);

    /// <summary>Opens <paramref name="url"/> (absolute, or a path on the web origin) and follows the redirects;
    /// <paramref name="stopBefore"/> stops before requesting a matching URL.</summary>
    public async Task<Landing> GoAsync(string url, Func<Uri, bool>? stopBefore = null)
    {
        var uri = new Uri(WebOrigin, url);
        return await FollowAsync(await SendAsync(new HttpRequestMessage(HttpMethod.Get, uri)), uri, [uri], stopBefore);
    }

    /// <summary>Submits the first form of <paramref name="page"/> (to its <c>action</c>, else the page's URL) with its hidden
    /// fields plus <paramref name="fields"/>, and follows the redirects.</summary>
    public async Task<Landing> SubmitAsync(Landing page, IDictionary<string, string> fields, Func<Uri, bool>? stopBefore = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(fields);
        var action = FormAction().Match(page.Html) is { Success: true } match && match.Groups["action"].Value.Length > 0
            ? new Uri(page.Url, WebUtility.HtmlDecode(match.Groups["action"].Value))
            : page.Url;
        var form = HiddenFields(page.Html);
        foreach (var (key, value) in fields)
        {
            form[key] = value;
        }

        var request = new HttpRequestMessage(HttpMethod.Post, action) { Content = new FormUrlEncodedContent(form) };
        return await FollowAsync(await SendAsync(request), action, [.. page.Visited, action], stopBefore);
    }

    /// <summary><c>GET /api/auth/me</c>: the status and, for 200, the user.</summary>
    public async Task<(HttpStatusCode Status, UserDto? User)> MeAsync()
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(WebOrigin, "/api/auth/me")));
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<UserDto>(ApiSession.Json, Ct) : null);
    }

    /// <summary>FR-536: <c>POST /api/auth/logout</c> as the web app sends it (the <c>XSRF-TOKEN</c> cookie echoed in
    /// <c>X-XSRF-TOKEN</c>); the status and <c>endSessionUrl</c>.</summary>
    public async Task<(HttpStatusCode Status, string? EndSessionUrl)> LogoutAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(WebOrigin, "/api/auth/logout"));
        if (WebCookie("XSRF-TOKEN") is { } xsrf)
        {
            request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf.Value));
        }

        using var response = await SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            return (response.StatusCode, null);
        }

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, body.RootElement.GetProperty("endSessionUrl").GetString());
    }

    public void Dispose()
    {
        _web.Dispose();
        _auth.Dispose();
    }

    private static bool IsServerSide(Uri uri) =>
        uri.Host == AuthOrigin.Host || (uri.Host == WebOrigin.Host && uri.AbsolutePath.StartsWith("/api/", StringComparison.Ordinal));

    private Cookie? Find(Uri origin, string name, string path) =>
        Cookies.GetCookies(new Uri(origin, path)).FirstOrDefault(c => c.Name == name);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        using (request)
        {
            var uri = request.RequestUri!;
            var client = uri.Host == AuthOrigin.Host ? _auth
                : uri.Host == WebOrigin.Host ? _web
                : throw new InvalidOperationException($"The test browser has no network: {uri.Host} is neither host.");
            return await client.SendAsync(request, Ct);
        }
    }

    private async Task<Landing> FollowAsync(HttpResponseMessage first, Uri requested, List<Uri> visited, Func<Uri, bool>? stopBefore)
    {
        var response = first;
        var current = requested;
        for (var hop = 0; ; hop++)
        {
            var status = response.StatusCode;
            if ((int)status is < 300 or >= 400 || response.Headers.Location is null)
            {
                var html = await response.Content.ReadAsStringAsync(Ct);
                response.Dispose();
                return new Landing(current, status, html, visited);
            }

            var next = new Uri(current, response.Headers.Location);
            response.Dispose();
            Assert.True(hop < MaxHops, $"More than {MaxHops} redirects: {string.Join(" → ", visited)}");
            if (!IsServerSide(next) || stopBefore?.Invoke(next) == true)
            {
                return new Landing(next, status, string.Empty, visited);
            }

            visited.Add(next);
            response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, next));
            current = next;
        }
    }

    private static Dictionary<string, string> HiddenFields(string html)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match input in InputTag().Matches(html))
        {
            var attributes = HtmlAttribute().Matches(input.Value).ToDictionary(
                a => a.Groups["name"].Value.ToLowerInvariant(), a => WebUtility.HtmlDecode(a.Groups["value"].Value), StringComparer.Ordinal);
            if (attributes.GetValueOrDefault("type") == "hidden" && attributes.TryGetValue("name", out var name))
            {
                fields[name] = attributes.GetValueOrDefault("value") ?? string.Empty;
            }
        }

        return fields;
    }

    [GeneratedRegex("""<form\b[^>]*\saction="(?<action>[^"]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex FormAction();

    [GeneratedRegex("""<input\b[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex InputTag();

    [GeneratedRegex("""\s(?<name>type|name|value)="(?<value>[^"]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlAttribute();
}
