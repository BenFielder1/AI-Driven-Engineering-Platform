using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using Tevrin.ConsumerApi.Configuration;
using Tevrin.Infrastructure;
using Tevrin.IntegrationTests.AuthServer;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.ConsumerApi;

/// <summary>
/// FR-489 (1.0.0, M103), SPEC §8 Tests: boots the consumer API (<c>Tevrin.ConsumerApi</c>) on the database of the "Api"
/// collection's <see cref="TevrinApiFactory"/>. Testing environment, issuer and audience as <see cref="TevrinAuthFactory"/>.
/// The key set is static (no discovery request): the auth host's keys when given, plus <see cref="TestKey"/>, so a test can
/// mint tokens that are expired or for another issuer or audience.
/// </summary>
public sealed class TevrinConsumerApiFactory(
    string connectionString, IEnumerable<SecurityKey>? authKeys = null, int requestsPerMinute = 100_000, int activeRunsPerApp = 10)
    : WebApplicationFactory<ConsumerAuthOptions>
{
    public const string Issuer = TevrinAuthFactory.Issuer;
    public const string Audience = TevrinAuthFactory.Audience;

    /// <summary>A signing key only the tests hold, trusted as if the auth host had published it.</summary>
    public static readonly RsaSecurityKey TestKey = new(RSA.Create(2048)) { KeyId = "consumer-tests" };

    public LogSink Logs { get; } = new();

    /// <summary>FR-502: stands in for Data Protection in every consumer API test; anything that resolves and uses it is
    /// recorded (and fails), so the host's request path provably never needs it.</summary>
    public RecordingDataProtection DataProtection { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
        // FR-499: each host's relay listener holds a database connection; off unless a test opts in.
        builder.UseSetting("Live:Relay:Enabled", "false");
        builder.UseSetting("Auth:Issuer", Issuer);
        builder.UseSetting("Auth:ConsumerAudience", Audience);
        builder.UseSetting("Consumer:Limits:RequestsPerMinute", requestsPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Consumer:Limits:ActiveRunsPerApp", activeRunsPerApp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.Services.AddSingleton<ILoggerProvider>(_ => new CapturingLoggerProvider(Logs));
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDataProtectionProvider>();
            services.AddSingleton<IDataProtectionProvider>(DataProtection);
        });
        builder.ConfigureTestServices(services => services.Configure<OpenIddictValidationOptions>(options =>
        {
            var configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
            foreach (var key in authKeys ?? [])
            {
                configuration.SigningKeys.Add(key);
            }

            configuration.SigningKeys.Add(TestKey);
            options.ConfigurationEndpoint = null;
            options.Configuration = configuration;
        }));
    }

    /// <summary>An access token signed with <see cref="TestKey"/>, shaped as the auth host issues them (FR-469).</summary>
    public static string Mint(
        string clientId, IEnumerable<string> scopes, string issuer = Issuer, string audience = Audience, TimeSpan? lifetime = null)
    {
        var now = DateTime.UtcNow;
        var expires = now + (lifetime ?? TimeSpan.FromMinutes(10));
        var notBefore = expires < now ? expires.AddMinutes(-10) : now;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            TokenType = "at+jwt",
            Issuer = issuer,
            Audience = audience,
            IssuedAt = notBefore,
            NotBefore = notBefore,
            Expires = expires,
            SigningCredentials = new SigningCredentials(TestKey, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = clientId,
                ["client_id"] = clientId,
                ["scope"] = string.Join(' ', scopes),
                ["jti"] = Guid.NewGuid().ToString("N"),
            },
        });
    }
}

/// <summary>FR-502: a Data Protection provider that records every protector asked of it and refuses to protect anything.</summary>
public sealed class RecordingDataProtection : IDataProtectionProvider
{
    private int _requests;

    public int Requests => _requests;

    public IDataProtector CreateProtector(string purpose)
    {
        Interlocked.Increment(ref _requests);
        throw new InvalidOperationException($"FR-502: the consumer API asked for a data protector ({purpose}).");
    }
}
