using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Auth.Server;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>FR-469, FR-470, FR-477, §4.110: the token endpoint. Client <c>c1</c> has permission for
/// <c>pack:acme-triage</c> only; <c>pack:secret-pack</c> exists but <c>c1</c> can't see it; <c>pack:nope</c> doesn't
/// exist. The disabled-app row is in <see cref="DeveloperAppTokenTests"/> (FR-473, M100).</summary>
[Collection(ApiTestGroup.Name)]
public sealed class AuthTokenEndpointTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;
    private HttpClient _client = null!;
    private (string Id, string Secret) _c1;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        _client = _auth.CreateClient();
        await _auth.EnsureScopesAsync(["pack:acme-triage", "pack:coach", "pack:secret-pack"], Ct);
        _c1 = await _auth.CreateClientAsync(["pack:acme-triage"], Ct);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _auth.DisposeAsync();
    }

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> TokenAsync(string? scope = null, string? secret = null, string grantType = "client_credentials")
    {
        using var request = TevrinAuthFactory.TokenRequest(_c1.Id, secret ?? _c1.Secret, scope, grantType);
        var response = await _client.SendAsync(request, Ct);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, doc.RootElement.Clone(), response);
    }

    [Fact]
    public async Task FR469_no_scope_gives_a_signed_at_jwt_for_the_consumer_audience_of_1800_seconds()
    {
        var (status, body, response) = await TokenAsync();
        using var owned = response;

        Assert.Equal(HttpStatusCode.OK, status);
        // expires_in is rounded down when the response is written, so it can read 1799; the token's own lifetime (exp - iat) is checked below.
        Assert.InRange(body.GetProperty("expires_in").GetInt32(), 1799, 1800);
        Assert.Equal("Bearer", body.GetProperty("token_type").GetString());
        Assert.False(body.TryGetProperty("scope", out _));
        var (header, payload) = TevrinAuthFactory.ReadJwt(body.GetProperty("access_token").GetString()!);
        Assert.Equal("at+jwt", header.GetProperty("typ").GetString());
        Assert.Equal("RS256", header.GetProperty("alg").GetString());
        Assert.False(header.TryGetProperty("enc", out _));
        Assert.Equal(TevrinAuthFactory.Issuer, payload.GetProperty("iss").GetString());
        var aud = payload.GetProperty("aud");
        Assert.Equal(TevrinAuthFactory.Audience, aud.ValueKind == JsonValueKind.Array ? Assert.Single(aud.EnumerateArray()).GetString() : aud.GetString());
        Assert.Equal(_c1.Id, payload.GetProperty("client_id").GetString());
        Assert.False(string.IsNullOrEmpty(payload.GetProperty("jti").GetString()));
        Assert.Equal(1800, payload.GetProperty("exp").GetInt64() - payload.GetProperty("iat").GetInt64());
        Assert.False(payload.TryGetProperty("scope", out _));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task FR470_section_4_110_a_permitted_pack_scope_is_issued()
    {
        var (status, body, response) = await TokenAsync("pack:acme-triage");
        using var owned = response;

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("pack:acme-triage", body.GetProperty("scope").GetString());
        // expires_in is rounded down when the response is written, so it can read 1799; the token's own lifetime (exp - iat) is checked below.
        Assert.InRange(body.GetProperty("expires_in").GetInt32(), 1799, 1800);
        var (_, payload) = TevrinAuthFactory.ReadJwt(body.GetProperty("access_token").GetString()!);
        Assert.Equal("pack:acme-triage", payload.GetProperty("scope").GetString());
    }

    [Theory]
    [InlineData("pack:acme-triage pack:coach")]
    [InlineData("pack:secret-pack")]
    [InlineData("pack:nope")]
    [InlineData("openid")]
    public async Task FR470_section_4_110_scopes_not_permitted_or_unknown_get_the_same_invalid_scope(string scope)
    {
        var (status, body, response) = await TokenAsync(scope);
        using var owned = response;

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_scope", body.GetProperty("error").GetString());
        Assert.Equal(ScopeRequestRules.InvalidScopeDescription, body.GetProperty("error_description").GetString());
    }

    [Fact]
    public async Task FR470_FR477_section_4_110_a_wrong_secret_is_invalid_client_audited_and_never_logged()
    {
        const string wrongSecret = "wrong-secret-6f1c2b9e0d7a4e3f";

        var (status, body, response) = await TokenAsync(secret: wrongSecret);
        using var owned = response;

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("invalid_client", body.GetProperty("error").GetString());
        await using var scope = _auth.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var payloads = await db.Events.AsNoTracking()
            .Where(e => e.Type == EventTypes.AppClientAuthFailed && e.Actor == TokenErrorAuditHandler.ClientActorPrefix + _c1.Id)
            .Select(e => e.Payload)
            .ToListAsync(Ct);
        var payload = Assert.Single(payloads);
        Assert.Contains(_c1.Id, payload, StringComparison.Ordinal);
        Assert.DoesNotContain(wrongSecret, payload, StringComparison.Ordinal);
        Assert.DoesNotContain(_auth.Logs.Entries, e => e.AllText.Contains(wrongSecret, StringComparison.Ordinal) || e.AllText.Contains(_c1.Secret, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("refresh_token")] // FR-530: the code flow (tevrin-web only) issues no refresh tokens
    public async Task FR468_FR530_section_4_110_other_grants_are_unsupported_grant_type(string grantType)
    {
        var (status, body, response) = await TokenAsync(grantType: grantType);
        using var owned = response;

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("unsupported_grant_type", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FR477_the_31st_token_request_from_one_client_in_a_minute_gets_429()
    {
        var (clientId, secret) = await _auth.CreateClientAsync([], Ct);
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 31; i++)
        {
            using var request = TevrinAuthFactory.TokenRequest(clientId, secret);
            using var response = await _client.SendAsync(request, Ct);
            statuses.Add(response.StatusCode);
            if (i == 30)
            {
                Assert.NotNull(response.Headers.RetryAfter);
                Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            }
        }

        Assert.All(statuses.Take(30), s => Assert.Equal(HttpStatusCode.OK, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[30]);
    }

    [Fact]
    public async Task FR477_a_wrong_secret_caller_from_another_address_cant_spend_a_clients_budget()
    {
        var (victimId, victimSecret) = await _auth.CreateClientAsync([], Ct);
        await using var addressed = _auth.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, TestClientAddress>()));
        using var client = addressed.CreateClient();

        var attacker = new List<HttpStatusCode>();
        for (var i = 0; i < 31; i++)
        {
            using var request = TevrinAuthFactory.TokenRequest(victimId, "guessed-secret");
            request.Headers.Add(TestClientAddress.Header, "10.0.0.66");
            using var response = await client.SendAsync(request, Ct);
            attacker.Add(response.StatusCode);
        }

        using var real = TevrinAuthFactory.TokenRequest(victimId, victimSecret);
        real.Headers.Add(TestClientAddress.Header, "10.0.0.1");
        using var realResponse = await client.SendAsync(real, Ct);

        Assert.All(attacker.Take(30), s => Assert.Equal(HttpStatusCode.Unauthorized, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, attacker[30]); // its own (client id, address) window
        Assert.Equal(HttpStatusCode.OK, realResponse.StatusCode);
    }

    /// <summary>Sets the connection's remote address from a test header (TestServer has none), first in the pipeline.</summary>
    private sealed class TestClientAddress : IStartupFilter
    {
        public const string Header = "X-Test-Client-Address";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[Header].ToString(), out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                await nextMiddleware(context);
            });
            next(app);
        };
    }
}
