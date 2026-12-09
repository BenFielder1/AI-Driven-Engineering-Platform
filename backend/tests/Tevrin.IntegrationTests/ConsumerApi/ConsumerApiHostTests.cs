using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Tevrin.ConsumerApi.Workflows;
using Tevrin.Domain.Common;
using Tevrin.IntegrationTests.AuthServer;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.ConsumerApi;

/// <summary>
/// FR-489, FR-490, FR-491, FR-495 (1.0.0, M103), §4.111: the consumer API end to end on the shared database: token
/// validation, the authorisation table and its WWW-Authenticate challenges, discovery, the body cap, the per-app rate
/// limit and the logs.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ConsumerApiHostTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinConsumerApiFactory _consumer = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _consumer = new TevrinConsumerApiFactory(api.ConnectionString);
        _client = _consumer.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _consumer.DisposeAsync();
    }

    private Task<HttpResponseMessage> GetAsync(string path, string? token, HttpClient? client = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return (client ?? _client).SendAsync(request, Ct);
    }

    private static string? Challenge(HttpResponseMessage response) =>
        response.Headers.WwwAuthenticate.Count == 0 ? null : string.Join(", ", response.Headers.WwwAuthenticate.Select(h => h.ToString()));

    /// <summary>A published user pack, an app of a new user with access to it, and a token with its scope.</summary>
    private async Task<(ProjectFixture Fixture, string Slug, ApiSession Owner, Guid AppId, string ClientId, string Token)> GrantedAsync()
    {
        var (fixture, slug) = await PublishedAsync(api);
        var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        return (fixture, slug, owner, app.App.Id, app.App.ClientId, TevrinConsumerApiFactory.Mint(app.App.ClientId, [ScopeRequestRules.PackScope(slug)]));
    }

    [Fact]
    public async Task FR489_FR495_no_token_is_401_UNAUTHENTICATED_with_a_bare_Bearer_challenge()
    {
        using var response = await GetAsync("/v1/workflows", null);

        await Problems.AssertAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        Assert.Equal("Bearer", Challenge(response));
    }

    public static TheoryData<string> InvalidTokens => new()
    {
        "not-a-jwt",
        TevrinConsumerApiFactory.Mint("app_x", [], lifetime: TimeSpan.FromMinutes(-5)),
        TevrinConsumerApiFactory.Mint("app_x", [], issuer: "https://other-auth.test/"),
        TevrinConsumerApiFactory.Mint("app_x", [], audience: "https://other-api.test/"),
        "tvn_" + new string('a', 40),
    };

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task FR489_S4_111_row_1_an_expired_foreign_or_non_jwt_token_or_a_PAT_is_401_invalid_token(string token)
    {
        using var response = await GetAsync("/v1/workflows", token);

        await Problems.AssertAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        Assert.Equal("Bearer error=\"invalid_token\"", Challenge(response));
    }

    [Fact]
    public async Task FR489_a_browser_session_cookie_is_not_a_credential()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/v1/workflows", UriKind.Relative));
        request.Headers.Add("Cookie", ".AspNetCore.Identity.Application=anything");

        using var response = await _client.SendAsync(request, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task FR490_FR491_a_granted_app_lists_and_describes_its_workflow_without_secret_values()
    {
        var (_, slug, owner, _, _, token) = await GrantedAsync();
        using (owner)
        {
            using var list = await GetAsync("/v1/workflows", token);
            var listed = await ProjectApi.ReadAsync<WorkflowListDto>(list);
            var summary = Assert.Single(listed.Items);
            Assert.Equal((slug, $"pack:{slug}", "1.0.0", false), (summary.Slug, summary.Scope, summary.LatestVersion, summary.Official));

            var detail = await ProjectApi.ReadAsync<WorkflowDto>(await GetAsync($"/v1/workflows/{slug}", token));
            Assert.Equal(("1.0.0", "1.0.0"), (detail.Version, detail.LatestVersion));
            Assert.Equal(["1.0.0"], detail.Versions);
            var pipeline = Assert.Single(detail.Pipelines);
            Assert.StartsWith($"{slug}.", pipeline.Id, StringComparison.Ordinal);
            Assert.NotEmpty(pipeline.ApprovalModes);
            Assert.All(detail.Secrets, s => Assert.DoesNotContain("value", JsonSerializer.Serialize(s), StringComparison.OrdinalIgnoreCase));

            var pinned = await ProjectApi.ReadAsync<WorkflowDto>(await GetAsync($"/v1/workflows/{slug}?version=1.0.0", token));
            Assert.Equal("1.0.0", pinned.Version);
            using var unknown = await GetAsync($"/v1/workflows/{slug}?version=9.9.9", token);
            await Problems.AssertAsync(unknown, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }
    }

    [Fact]
    public async Task FR491_FR484_an_official_pack_is_described_too()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, "coach");
        var token = TevrinConsumerApiFactory.Mint(app.App.ClientId, ["pack:coach"]);

        var listed = await ProjectApi.ReadAsync<WorkflowListDto>(await GetAsync("/v1/workflows", token));
        Assert.True(Assert.Single(listed.Items, i => i.Slug == "coach").Official);

        var detail = await ProjectApi.ReadAsync<WorkflowDto>(await GetAsync("/v1/workflows/coach", token));
        Assert.NotEmpty(detail.Pipelines);
        Assert.All(detail.Pipelines, p => Assert.DoesNotContain('.', p.Id));
    }

    [Fact]
    public async Task FR490_S4_111_row_4_a_pack_the_app_was_never_granted_is_404_like_an_unknown_one()
    {
        var (_, _, owner, _, clientId, _) = await GrantedAsync();
        using (owner)
        {
            var (_, other) = await PublishedAsync(api);
            var token = TevrinConsumerApiFactory.Mint(clientId, [ScopeRequestRules.PackScope(other), "pack:nope"]);

            using var never = await GetAsync($"/v1/workflows/{other}", token);
            await Problems.AssertAsync(never, HttpStatusCode.NotFound, ErrorCodes.NotFound);
            using var unknown = await GetAsync("/v1/workflows/nope", token);
            await Problems.AssertAsync(unknown, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }
    }

    [Fact]
    public async Task FR490_FR495_S4_111_row_5_a_token_without_the_packs_scope_is_403_INSUFFICIENT_SCOPE()
    {
        var (_, slug, owner, _, clientId, _) = await GrantedAsync();
        using (owner)
        {
            using var response = await GetAsync($"/v1/workflows/{slug}", TevrinConsumerApiFactory.Mint(clientId, ["pack:coach"]));

            await Problems.AssertAsync(response, HttpStatusCode.Forbidden, ErrorCodes.InsufficientScope);
            Assert.Equal($"Bearer error=\"insufficient_scope\", scope=\"pack:{slug}\"", Challenge(response));
        }
    }

    [Fact]
    public async Task FR490_S4_111_row_6_after_the_publisher_blocks_the_app_its_unexpired_token_is_403_ACCESS_REVOKED()
    {
        var (fixture, slug, owner, appId, _, token) = await GrantedAsync();
        using (owner)
        {
            Assert.Equal(HttpStatusCode.OK, (await GetAsync($"/v1/workflows/{slug}", token)).StatusCode);

            using var block = await fixture.Owner.Client.PostAsync(new Uri($"{PackAccess(fixture)}/{appId}/block", UriKind.Relative), null, Ct);
            Assert.True(block.IsSuccessStatusCode);

            using var response = await GetAsync($"/v1/workflows/{slug}", token);
            await Problems.AssertAsync(response, HttpStatusCode.Forbidden, ErrorCodes.AccessRevoked);
            Assert.Equal($"Bearer error=\"insufficient_scope\", scope=\"pack:{slug}\"", Challenge(response));
            Assert.Empty((await ProjectApi.ReadAsync<WorkflowListDto>(await GetAsync("/v1/workflows", token))).Items);
        }
    }

    [Fact]
    public async Task FR490_S4_111_row_2_a_disabled_apps_unexpired_token_is_403_APP_DISABLED()
    {
        var (_, slug, owner, appId, _, token) = await GrantedAsync();
        using (owner)
        {
            using var disable = await owner.Client.PostAsync(new Uri($"/api/apps/{appId}/disable", UriKind.Relative), null, Ct);
            Assert.True(disable.IsSuccessStatusCode);

            using var response = await GetAsync($"/v1/workflows/{slug}", token);
            await Problems.AssertAsync(response, HttpStatusCode.Forbidden, ErrorCodes.AppDisabled);
            Assert.Equal("Bearer error=\"invalid_token\"", Challenge(response));
        }
    }

    [Fact]
    public async Task FR489_a_token_issued_by_the_auth_host_is_accepted()
    {
        await using var auth = new TevrinAuthFactory(api.ConnectionString);
        using var authClient = auth.CreateClient();
        var (_, slug) = await PublishedAsync(api);
        using var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        {
            using var tokenRequest = TevrinAuthFactory.TokenRequest(app.App.ClientId, app.ClientSecret, ScopeRequestRules.PackScope(slug));
            using var tokenResponse = await authClient.SendAsync(tokenRequest, Ct);
            using var issued = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(Ct));
            var accessToken = issued.RootElement.GetProperty("access_token").GetString()!;
            using var discovery = JsonDocument.Parse(await authClient.GetStringAsync(new Uri("/.well-known/openid-configuration", UriKind.Relative), Ct));
            var jwksPath = new Uri(discovery.RootElement.GetProperty("jwks_uri").GetString()!).PathAndQuery;
            var keys = new JsonWebKeySet(await authClient.GetStringAsync(new Uri(jwksPath, UriKind.Relative), Ct)).GetSigningKeys();

            await using var consumer = new TevrinConsumerApiFactory(api.ConnectionString, keys);
            using var client = consumer.CreateClient();

            using var response = await GetAsync($"/v1/workflows/{slug}", accessToken, client);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task FR495_a_body_over_1_MB_is_413()
    {
        using var content = new ByteArrayContent(new byte[(1024 * 1024) + 1]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var response = await _client.PostAsync(new Uri("/v1/workflows", UriKind.Relative), content, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(ErrorCodes.Validation, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task FR495_the_per_app_limit_answers_429_RATE_LIMITED_with_Retry_After()
    {
        var (_, _, owner, _, _, token) = await GrantedAsync();
        using (owner)
        {
            await using var limited = new TevrinConsumerApiFactory(api.ConnectionString, requestsPerMinute: 2);
            using var client = limited.CreateClient();
            for (var i = 0; i < 2; i++)
            {
                Assert.Equal(HttpStatusCode.OK, (await GetAsync("/v1/workflows", token, client)).StatusCode);
            }

            using var response = await GetAsync("/v1/workflows", token, client);

            await Problems.AssertAsync(response, (HttpStatusCode)429, ErrorCodes.RateLimited);
            Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        }
    }

    [Fact]
    public async Task FR495_the_access_token_is_never_logged()
    {
        var (_, slug, owner, _, _, token) = await GrantedAsync();
        using (owner)
        {
            await GetAsync($"/v1/workflows/{slug}", token);
            await GetAsync("/v1/workflows", token + "x");

            Assert.NotEmpty(_consumer.Logs.Entries);
            Assert.DoesNotContain(_consumer.Logs.Entries, e => e.AllText.Contains(token, StringComparison.Ordinal));
            Assert.DoesNotContain(_consumer.Logs.Entries, e => e.AllText.Contains("Authorization", StringComparison.OrdinalIgnoreCase) && e.AllText.Contains("Bearer ", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task FR489_FR490_a_valid_token_gets_through_the_filter_to_the_handler()
    {
        var (_, slug, owner, _, _, token) = await GrantedAsync();
        using (owner)
        {
            using var list = await GetAsync("/v1/workflows", token);
            using var detail = await GetAsync($"/v1/workflows/{slug}", token);

            Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (list.StatusCode, detail.StatusCode));
            Assert.Empty(list.Headers.WwwAuthenticate);
        }
    }

    [Fact]
    public async Task FR490_the_slug_is_matched_without_case_and_the_scope_checked_against_the_stored_slug()
    {
        var (_, slug, owner, _, _, token) = await GrantedAsync();
        using (owner)
        {
            var detail = await ProjectApi.ReadAsync<WorkflowDto>(await GetAsync($"/v1/workflows/{slug.ToUpperInvariant()}", token));

            Assert.Equal(slug, detail.Slug);
        }
    }

    [Fact]
    public async Task FR489_FR502_the_host_never_resolves_data_protection()
    {
        var (_, slug, owner, _, _, token) = await GrantedAsync();
        using (owner)
        {
            await GetAsync("/v1/workflows", null);
            await GetAsync("/v1/workflows", "not-a-jwt");
            await GetAsync("/v1/workflows", token);
            await GetAsync($"/v1/workflows/{slug}", token);
            await GetAsync("/health/ready", null);

            Assert.Equal(0, _consumer.DataProtection.Requests);
        }
    }

    [Fact]
    public async Task FR489_the_health_endpoints_answer_without_a_token()
    {
        using var live = await _client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);
        using var ready = await _client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }
}
