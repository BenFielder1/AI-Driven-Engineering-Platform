using Tevrin.Auth.Configuration;
using Tevrin.Auth.Hardening;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Apps;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-468–FR-470, SPEC §8.1, D-1.0.0-19: OpenIddict Server on the one database. Discovery, JWKS and token endpoints
/// only; the client credentials grant only (authorization, device, userinfo, end-session, introspection and revocation
/// stay off: their endpoints aren't set). The issuer is <c>Auth:Issuer</c>. Access tokens are signed, not encrypted,
/// JWTs of 30 minutes. Scopes are checked by <see cref="ScopePermissionHandler"/>, and aren't listed in discovery.
/// </summary>
public static class AuthServerSetup
{
    public const string ConfigurationEndpointPath = ".well-known/openid-configuration";
    public const string JwksEndpointPath = ".well-known/jwks";
    public const string TokenEndpointPath = "connect/token";
    public const string RegistrationEndpointPath = "connect/register";

    /// <summary>FR-469: access tokens live 30 minutes (<c>expires_in: 1800</c>).</summary>
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(30);

    /// <param name="services">The host's services.</param>
    /// <param name="startup">The issuer and certificates (<see cref="AuthStartup.CanStart"/>); a missing kind of
    /// certificate means an ephemeral key (Development and Testing only).</param>
    /// <param name="allowPlainHttp">Serve OpenIddict over HTTP: Development and Testing (the dev loop on :5081, tests), or
    /// a loopback issuer (<see cref="AuthConfigurationRules.AllowsPlainHttp"/>). Elsewhere HTTPS is required, from the
    /// platform edge through the forwarded headers.</param>
    public static IServiceCollection AddTevrinAuthServer(this IServiceCollection services, AuthStartup startup, bool allowPlainHttp)
    {
        ArgumentNullException.ThrowIfNull(startup);
        var issuer = startup.Issuer ?? throw new InvalidOperationException("The auth host can't start: " + AuthConfigurationRules.IssuerKey + " is not set.");

        // FR-477: the per-client token limit, counted after client authentication (ClientRateLimitHandler).
        services.AddSingleton<ClientTokenRateLimiter>();

        // FR-474: the registration endpoint creates apps with the same store as the API (FR-472).
        services.AddScoped<DeveloperAppStore>();

        services.AddOpenIddict()
            .AddCore(core => core.UseTevrinStore())
            .AddServer(server =>
            {
                server.SetIssuer(issuer);
                server.SetConfigurationEndpointUris(ConfigurationEndpointPath)
                    .SetJsonWebKeySetEndpointUris(JwksEndpointPath)
                    .SetTokenEndpointUris(TokenEndpointPath);

                server.AllowClientCredentialsFlow();
                server.SetAccessTokenLifetime(AccessTokenLifetime);
                server.DisableAccessTokenEncryption();

                // FR-470: one answer for unknown and not-permitted scopes (ScopePermissionHandler); no scope in discovery.
                server.DisableScopeValidation();
                server.IgnoreScopePermissions();
                server.Configure(options => options.Scopes.Clear());

                if (startup.SigningCertificates.Count == 0)
                {
                    server.AddEphemeralSigningKey();
                }

                foreach (var certificate in startup.SigningCertificates)
                {
                    server.AddSigningCertificate(certificate);
                }

                if (startup.EncryptionCertificates.Count == 0)
                {
                    server.AddEphemeralEncryptionKey();
                }

                foreach (var certificate in startup.EncryptionCertificates)
                {
                    server.AddEncryptionCertificate(certificate);
                }

                server.AddEventHandler(ClientRateLimitHandler.Descriptor);
                server.AddEventHandler(DisabledAppHandler.Descriptor);
                server.AddEventHandler(ScopePermissionHandler.Descriptor);
                server.AddEventHandler(ClientCredentialsHandler.Descriptor);
                server.AddEventHandler(AppLastUsedHandler.Descriptor);
                server.AddEventHandler(GrantedScopeResponseHandler.Descriptor);
                server.AddEventHandler(RegistrationEndpointMetadataHandler.Descriptor);
                server.AddEventHandler(TokenErrorAuditHandler.Descriptor);

                var aspNetCore = server.UseAspNetCore();
                if (allowPlainHttp)
                {
                    aspNetCore.DisableTransportSecurityRequirement();
                }
            });

        return services;
    }
}
