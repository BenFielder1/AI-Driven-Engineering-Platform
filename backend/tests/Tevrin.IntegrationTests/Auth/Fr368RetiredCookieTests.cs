using System.Net;
using System.Net.Http.Json;
using Tevrin.Api.Auth;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Auth;

/// <summary>
/// FR-368 (§4.85, amends FR-326): a browser holding only the pre-0.8.0 <c>aide.auth</c> cookie (or <c>aide.af</c>) is
/// no longer signed in or moved: the request is anonymous and no <c>tevrin.auth</c> cookie is issued. Users sign in again.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class Fr368RetiredCookieTests(TevrinApiFactory factory)
{
    private const string OldAuthCookie = "aide.auth";
    private const string OldAntiforgeryCookie = "aide.af";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR368_A_browser_holding_only_aide_auth_gets_401_and_no_tevrin_auth_cookie()
    {
        // A real session ticket, presented under the old name: it would decrypt, but the old name isn't read.
        using var session = await ApiSession.RegisterAsync(factory);
        var ticket = CookieValue(session, AuthConstants.AuthCookieName);
        using var browser = factory.CreateDefaultClient(TevrinApiFactory.BaseUri);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.TryAddWithoutValidation("Cookie", $"{OldAuthCookie}={ticket}");

        var response = await browser.SendAsync(request, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        var setCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : [];
        Assert.DoesNotContain(setCookies, c => c.StartsWith(AuthConstants.AuthCookieName + "=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR368_The_same_ticket_under_tevrin_auth_still_signs_in()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        var ticket = CookieValue(session, AuthConstants.AuthCookieName);
        using var browser = factory.CreateDefaultClient(TevrinApiFactory.BaseUri);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.TryAddWithoutValidation("Cookie", $"{AuthConstants.AuthCookieName}={ticket}");

        var response = await browser.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task FR368_A_form_with_only_the_aide_af_cookie_fails_antiforgery()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        var ticket = CookieValue(session, AuthConstants.AuthCookieName);
        var cookieToken = CookieValue(session, AuthConstants.AntiforgeryCookieName);
        using var browser = factory.CreateDefaultClient(TevrinApiFactory.BaseUri);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/tokens") { Content = JsonContent.Create(new { name = "cli" }) };
        request.Headers.TryAddWithoutValidation(
            "Cookie", $"{AuthConstants.AuthCookieName}={ticket}; {OldAntiforgeryCookie}={cookieToken}");
        request.Headers.TryAddWithoutValidation(AuthConstants.XsrfHeaderName, session.XsrfToken);

        var response = await browser.SendAsync(request, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Forbidden, "ANTIFORGERY");
    }

    private static string CookieValue(ApiSession session, string name) =>
        session.Cookies.Container.GetCookies(TevrinApiFactory.BaseUri)[name]?.Value
            ?? throw new InvalidOperationException($"The session has no {name} cookie.");
}
