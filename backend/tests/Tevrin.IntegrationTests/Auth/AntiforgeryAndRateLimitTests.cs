using System.Net;
using System.Net.Http.Json;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Auth;

/// <summary>§8 NFR-SEC: antiforgery on cookie-authenticated mutations. FR-538 (1.0.0) removed <c>/api/auth/login</c> and
/// <c>/api/auth/register</c>; their rate limits live on <c>auth</c> (<c>WebSignInAccountTests</c>).</summary>
[Collection(ApiTestGroup.Name)]
public sealed class AntiforgeryAndRateLimitTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NFR_SEC_Antiforgery_endpoint_issues_a_readable_XSRF_TOKEN_cookie()
    {
        using var session = new ApiSession(factory);

        var response = await session.Client.GetAsync(new Uri("/api/auth/antiforgery", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        var xsrf = cookies.Single(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal));
        Assert.DoesNotContain("httponly", xsrf, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(cookies, c => c.StartsWith("tevrin.af=", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task NFR_SEC_Cookie_mutation_without_the_XSRF_header_returns_403_ANTIFORGERY()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        session.SendXsrfHeader = false;

        var response = await session.Client.PostAsJsonAsync("/api/me/tokens", new { name = "cli" }, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Forbidden, "ANTIFORGERY");
    }

    [Fact]
    public async Task NFR_SEC_Cookie_mutation_with_a_wrong_XSRF_header_returns_403_ANTIFORGERY()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/tokens") { Content = JsonContent.Create(new { name = "cli" }) };
        request.Headers.Add("X-XSRF-TOKEN", "forged");

        var response = await session.Client.SendAsync(request, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Forbidden, "ANTIFORGERY");
    }

    [Fact]
    public async Task NFR_SEC_Token_issued_to_another_user_is_rejected()
    {
        using var victim = await ApiSession.RegisterAsync(factory);
        using var attacker = await ApiSession.RegisterAsync(factory);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/tokens") { Content = JsonContent.Create(new { name = "cli" }) };
        request.Headers.Add("X-XSRF-TOKEN", attacker.XsrfToken);

        var response = await victim.Client.SendAsync(request, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Forbidden, "ANTIFORGERY");
    }

    [Fact]
    public async Task NFR_SEC_Cookie_mutation_with_the_XSRF_header_succeeds()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        var response = await session.Client.PostAsJsonAsync("/api/me/tokens", new { name = "cli" }, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task NFR_SEC_Token_fetched_from_the_antiforgery_endpoint_works_after_sign_in()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        await session.Client.GetAsync(new Uri("/api/auth/antiforgery", UriKind.Relative), Ct);

        var response = await session.Client.PostAsJsonAsync("/api/me/tokens", new { name = "cli" }, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
