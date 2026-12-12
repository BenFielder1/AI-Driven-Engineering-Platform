using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using Tevrin.Auth.Configuration;
using Tevrin.Infrastructure;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-468 (1.0.0), SPEC §8 Tests: boots the auth host (<c>Tevrin.Auth</c>) on the database of the "Api" collection's
/// <see cref="TevrinApiFactory"/>, which applied the migrations (only <c>api</c> migrates). Testing environment: ephemeral
/// keys and plain HTTP. FR-531: the web client is configured (<see cref="WebClientId"/>, <see cref="WebCallback"/>). The per-IP limits are raised (every test request comes from one address); the per-client token
/// limit keeps its real value (FR-477).
/// </summary>
public sealed class TevrinAuthFactory(string connectionString) : WebApplicationFactory<AuthServerOptions>
{
    public const string Issuer = "https://auth.tevrin.test/";
    public const string Audience = "https://api.tevrin.test/";

    /// <summary>FR-531: the web client the host syncs at start-up.</summary>
    public const string WebClientId = "tevrin-web";
    public const string WebClientSecret = "web-client-secret-for-tests";
    public const string WebOrigin = "https://web.tevrin.test";
    public const string WebCallback = WebOrigin + "/api/auth/oidc/callback";
    public const string WebPostLogout = WebOrigin + "/";

    public LogSink Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
        // FR-499: each host's relay listener holds a database connection; off unless a test opts in.
        builder.UseSetting("Live:Relay:Enabled", "false");
        builder.UseSetting("Auth:Issuer", Issuer);
        builder.UseSetting("Auth:ConsumerAudience", Audience);
        builder.UseSetting("Auth:RateLimits:TokenPerIpPerMinute", "100000");
        builder.UseSetting("Auth:RateLimits:RegisterPerIpPerHour", "100000");
        // FR-533: the account forms' per-IP limits are raised too (lockout needs 10 posts); a test sets them back.
        builder.UseSetting("Auth:RateLimits:SignInPerIpPerMinute", "100000");
        builder.UseSetting("Auth:RateLimits:AccountRegisterPerIpPerMinute", "100000");
        builder.UseSetting("Auth:WebClient:ClientSecret", WebClientSecret);
        builder.UseSetting("Auth:WebClient:RedirectUris:0", WebCallback);
        builder.UseSetting("Auth:WebClient:PostLogoutRedirectUris:0", WebPostLogout);
        builder.UseSetting("App:PublicBaseUrl", WebOrigin);
        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.Services.AddSingleton<ILoggerProvider>(_ => new CapturingLoggerProvider(Logs));
        });
    }

    /// <summary>Registers the scopes (each with the consumer API as its resource) if they don't exist yet.</summary>
    public async Task EnsureScopesAsync(IEnumerable<string> names, CancellationToken cancellationToken)
    {
        await using var scope = Services.CreateAsyncScope();
        var scopes = scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
        foreach (var name in names)
        {
            if (await scopes.FindByNameAsync(name, cancellationToken) is null)
            {
                await scopes.CreateAsync(new OpenIddictScopeDescriptor { Name = name, Resources = { Audience } }, cancellationToken);
            }
        }
    }

    /// <summary>A confidential client-credentials client (as M100's apps will be) with permission for
    /// <paramref name="scopes"/>; returns its id and secret.</summary>
    public async Task<(string ClientId, string Secret)> CreateClientAsync(IEnumerable<string> scopes, CancellationToken cancellationToken)
    {
        var clientId = "app_" + Guid.NewGuid().ToString("N");
        var secret = "secret-" + Guid.NewGuid().ToString("N");
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientSecret = secret,
            ClientType = ClientTypes.Confidential,
            Permissions = { Permissions.Endpoints.Token, Permissions.GrantTypes.ClientCredentials },
        };
        foreach (var name in scopes)
        {
            descriptor.Permissions.Add(ScopeRequestRules.ScopePermission(name));
        }

        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>().CreateAsync(descriptor, cancellationToken);
        return (clientId, secret);
    }

    /// <summary>A client-credentials token request with HTTP Basic credentials.</summary>
    public static HttpRequestMessage TokenRequest(string clientId, string secret, string? scope = null, string grantType = "client_credentials")
    {
        var form = new Dictionary<string, string> { ["grant_type"] = grantType };
        if (scope is not null)
        {
            form["scope"] = scope;
        }

        var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/connect/token", UriKind.Relative)) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(secret)}")));
        return request;
    }

    /// <summary>A JWT's header and payload (no signature check: the tests read what was issued).</summary>
    public static (JsonElement Header, JsonElement Payload) ReadJwt(string jwt)
    {
        var parts = jwt.Split('.');
        return (Decode(parts[0]), Decode(parts[1]));

        static JsonElement Decode(string part)
        {
            var base64 = part.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(base64));
            return doc.RootElement.Clone();
        }
    }
}
