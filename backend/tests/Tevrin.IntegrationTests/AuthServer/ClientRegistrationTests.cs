using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Apps;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>FR-474, FR-475, D-1.0.0-15 (1.0.0), RFC 7591: <c>POST /connect/register</c> with an initial access token
/// from <c>POST /api/apps/initial-access-tokens</c>.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class ClientRegistrationTests(TevrinApiFactory api) : IAsyncLifetime
{
    private const string Profile = """{"client_name":"Registered bot","grant_types":["client_credentials"],"client_uri":"https://bot.example","token_endpoint_auth_method":"client_secret_post"}""";

    private TevrinAuthFactory _auth = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        _client = _auth.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _auth.DisposeAsync();
    }

    [Fact]
    public async Task FR474_FR475_a_token_registers_once_then_gets_invalid_token_and_one_app_exists()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var token = await InitialAccessTokenAsync(owner);

        var (first, body) = await RegisterAsync(token, Profile);
        var (second, secondBody) = await RegisterAsync(token, Profile.Replace("Registered bot", "Another", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.Created, first);
        Assert.StartsWith("app_", body.GetProperty("client_id").GetString(), StringComparison.Ordinal);
        Assert.Matches("^tevrin_cs_", body.GetProperty("client_secret").GetString()!);
        Assert.True(body.GetProperty("client_id_issued_at").GetInt64() > 0);
        Assert.Equal(0, body.GetProperty("client_secret_expires_at").GetInt64());
        Assert.Equal("Registered bot", body.GetProperty("client_name").GetString());
        Assert.Equal("https://bot.example", body.GetProperty("client_uri").GetString());
        Assert.Equal("client_secret_post", body.GetProperty("token_endpoint_auth_method").GetString());
        Assert.Equal("client_credentials", Assert.Single(body.GetProperty("grant_types").EnumerateArray()).GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, second);
        Assert.Equal("invalid_token", secondBody.GetProperty("error").GetString());

        var apps = await owner.Client.GetFromJsonAsync<List<DeveloperAppDto>>("/api/apps", ApiSession.Json, Ct);
        var app = Assert.Single(apps!);
        Assert.Equal(body.GetProperty("client_id").GetString(), app.ClientId);
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var registered = Assert.Single(
            await db.Events.AsNoTracking().Where(e => e.Type == EventTypes.AppRegistered).ToListAsync(Ct),
            e => e.Payload.Contains(app.ClientId, StringComparison.Ordinal));
        Assert.Contains("registration", registered.Payload, StringComparison.Ordinal);
        Assert.Equal(owner.User!.Id.ToString(), registered.Actor);
    }

    [Fact]
    public async Task FR474_FR475_two_parallel_registrations_with_one_token_create_exactly_one_app()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var token = await InitialAccessTokenAsync(owner);

        var results = await Task.WhenAll(
            RegisterAsync(token, Profile),
            RegisterAsync(token, Profile.Replace("Registered bot", "Parallel bot", StringComparison.Ordinal)));

        Assert.Single(results, r => r.Status == HttpStatusCode.Created);
        var refused = Assert.Single(results, r => r.Status == HttpStatusCode.Unauthorized);
        Assert.Equal("invalid_token", refused.Body.GetProperty("error").GetString());
        var apps = await owner.Client.GetFromJsonAsync<List<DeveloperAppDto>>("/api/apps", ApiSession.Json, Ct);
        Assert.Single(apps!);
    }

    [Fact]
    public async Task FR474_FR477_a_body_over_64_KB_gets_invalid_client_metadata_and_leaves_the_token_usable()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var token = await InitialAccessTokenAsync(owner);
        var large = $$"""{"client_name":"Big","grant_types":["client_credentials"],"padding":"{{new string('x', 70 * 1024)}}"}""";

        var (status, body) = await RegisterAsync(token, large);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_client_metadata", body.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(token, Profile)).Status);
    }

    [Fact]
    public async Task FR474_registered_credentials_get_a_token()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var (_, body) = await RegisterAsync(await InitialAccessTokenAsync(owner), Profile);

        using var request = TevrinAuthFactory.TokenRequest(body.GetProperty("client_id").GetString()!, body.GetProperty("client_secret").GetString()!);
        using var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task FR474_redirect_uris_give_invalid_client_metadata_create_nothing_and_leave_the_token_usable()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var token = await InitialAccessTokenAsync(owner);

        var (status, body) = await RegisterAsync(token, """{"client_name":"x","grant_types":["client_credentials"],"redirect_uris":["https://x.example/cb"]}""");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_client_metadata", body.GetProperty("error").GetString());
        var apps = await owner.Client.GetFromJsonAsync<List<DeveloperAppDto>>("/api/apps", ApiSession.Json, Ct);
        Assert.Empty(apps!);
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(token, Profile)).Status);
    }

    [Fact]
    public async Task FR474_no_token_an_unknown_token_or_an_expired_token_gets_invalid_token()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var expired = await InitialAccessTokenAsync(owner);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            var hash = Tevrin.Platform.Domain.Apps.InitialAccessTokenRules.Hash(expired);
            await db.InitialAccessTokens.Where(t => t.TokenHash == hash)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await RegisterAsync(null, Profile)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RegisterAsync(Tevrin.Platform.Domain.Apps.InitialAccessTokenRules.Format(new byte[32]), Profile)).Status);
        var (status, body) = await RegisterAsync(expired, Profile);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("invalid_token", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FR474_FR477_the_answer_is_not_stored_and_the_token_and_secret_are_never_logged()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var token = await InitialAccessTokenAsync(owner);

        using var request = Request(token, Profile);
        using var response = await _client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        var secret = JsonDocument.Parse(text).RootElement.GetProperty("client_secret").GetString()!;

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.DoesNotContain(_auth.Logs.Entries, e => e.Message.Contains(token, StringComparison.Ordinal) || e.Message.Contains(secret, StringComparison.Ordinal));
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> RegisterAsync(string? token, string json)
    {
        using var request = Request(token, json);
        using var response = await _client.SendAsync(request, Ct);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, doc.RootElement.Clone());
    }

    private static HttpRequestMessage Request(string? token, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/connect/register", UriKind.Relative))
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static async Task<string> InitialAccessTokenAsync(ApiSession session)
    {
        using var response = await session.Client.PostAsync(new Uri("/api/apps/initial-access-tokens", UriKind.Relative), null, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedInitialAccessTokenDto>(ApiSession.Json, Ct))!.Token;
    }
}
