using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Tevrin.Auth.Configuration;
using Tevrin.Auth.Server;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>FR-468, FR-469, FR-477: the auth host's discovery, keys, health, registration stand-in and start-up refusal.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class AuthDiscoveryTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _auth.DisposeAsync();

    [Fact]
    public async Task FR468_FR530_discovery_names_the_configured_issuer_the_two_grants_and_the_registration_endpoint()
    {
        // FR-530 amends FR-468: the authorization code grant and the authorize and end-session endpoints are added
        // (checked in WebSignInTests); userinfo, device, introspection and revocation stay off.
        using var client = _auth.CreateClient();

        using var response = await client.GetAsync(new Uri("/.well-known/openid-configuration", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var root = doc.RootElement;
        Assert.Equal(TevrinAuthFactory.Issuer, root.GetProperty("issuer").GetString());
        Assert.Equal(["authorization_code", "client_credentials"], root.GetProperty("grant_types_supported").EnumerateArray().Select(e => e.GetString()).Order(StringComparer.Ordinal));
        Assert.Equal(TevrinAuthFactory.Issuer + "connect/register", root.GetProperty(RegistrationEndpointMetadataHandler.MetadataName).GetString());
        Assert.Equal(TevrinAuthFactory.Issuer + ".well-known/jwks", root.GetProperty("jwks_uri").GetString());
        Assert.Equal(TevrinAuthFactory.Issuer + "connect/token", root.GetProperty("token_endpoint").GetString());
        foreach (var off in new[] { "device_authorization_endpoint", "userinfo_endpoint", "introspection_endpoint", "revocation_endpoint" })
        {
            Assert.False(root.TryGetProperty(off, out _), off);
        }

        Assert.True(!root.TryGetProperty("scopes_supported", out var scopes) || scopes.GetArrayLength() == 0);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task FR468_FR469_jwks_publishes_the_rsa_signing_key()
    {
        using var client = _auth.CreateClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync(new Uri("/.well-known/jwks", UriKind.Relative), Ct));

        Assert.Contains(doc.RootElement.GetProperty("keys").EnumerateArray(), k => k.GetProperty("kty").GetString() == "RSA" && k.GetProperty("use").GetString() == "sig");
    }

    [Fact]
    public async Task FR468_health_live_and_ready_answer_with_no_store()
    {
        using var client = _auth.CreateClient();

        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("no-store", ready.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task FR468_FR474_register_answers_invalid_token_to_a_malformed_initial_access_token()
    {
        using var client = _auth.CreateClient();
        using var content = new StringContent("""{"client_name":"x","grant_types":["client_credentials"]}""", System.Text.Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/connect/register", UriKind.Relative)) { Content = content };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "tevrin_iat_not-a-token");

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("invalid_token", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task FR469_production_without_a_signing_certificate_does_not_start_and_logs_one_line_naming_it()
    {
        await using var production = _auth.WithWebHostBuilder(b => b.UseEnvironment("Production"));

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var client = production.CreateClient();
            using var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);
        });

        var refusals = _auth.Logs.Entries.Where(e => e.Level == LogLevel.Error && e.Category == AuthStartupLog.Category).ToList();
        Assert.Single(refusals, e => e.Message.Contains(AuthConfigurationRules.SigningCertificatesKey, StringComparison.Ordinal));
    }
}
