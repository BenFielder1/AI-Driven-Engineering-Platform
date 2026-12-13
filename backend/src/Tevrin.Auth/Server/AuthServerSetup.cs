using Tevrin.Auth.Configuration;
using Tevrin.Auth.Hardening;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Apps;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-468–FR-470, FR-530 (1.0.0), SPEC §8.1, D-1.0.0-19: OpenIddict Server on the one database. Discovery, JWKS, token,
/// authorization and end-session endpoints (device, userinfo, introspection and revocation stay off: their endpoints
/// aren't set). Two grants: client credentials for developer apps, and the authorization code with PKCE (<c>S256</c>
/// only, always required, <c>response_mode=query</c>) for the web client only (<see cref="AuthorizeRequestHandler"/>).
/// No refresh tokens, implicit or hybrid flows. The issuer is <c>Auth:Issuer</c>. Access tokens are signed, not
/// encrypted, JWTs of 30 minutes; identity tokens and codes last 5 minutes. Scopes are checked by
/// <see cref="ScopePermissionHandler"/> (pack scopes) and <see cref="AuthorizeRequestRules"/> (<c>openid email
/// profile</c>), and aren't listed in discovery.
/// </summary>
public static class AuthServerSetup
{
    public const string ConfigurationEndpointPath = ".well-known/openid-configuration";
    public const string JwksEndpointPath = ".well-known/jwks";
    public const string TokenEndpointPath = "connect/token";
    public const string RegistrationEndpointPath = "connect/register";
    public const string AuthorizationEndpointPath = "connect/authorize";
    public const string EndSessionEndpointPath = "connect/endsession";

    /// <summary>FR-469: access tokens live 30 minutes (<c>expires_in: 1800</c>).</summary>
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(30);

    /// <summary>FR-530: identity tokens live 5 minutes.</summary>
    public static readonly TimeSpan IdentityTokenLifetime = TimeSpan.FromMinutes(5);

    /// <summary>§4.123: a code is single use and lives 5 minutes.</summary>
    public static readonly TimeSpan AuthorizationCodeLifetime = TimeSpan.FromMinutes(5);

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

        // FR-531: the web client is created or updated from configuration at start-up.
        services.AddSingleton<WebClientSync>();
        services.AddHostedService(sp => sp.GetRequiredService<WebClientSync>());

        services.AddOpenIddict()
            .AddCore(core => core.UseTevrinStore())
            .AddServer(server =>
            {
                server.SetIssuer(issuer);
                server.SetConfigurationEndpointUris(ConfigurationEndpointPath)
                    .SetJsonWebKeySetEndpointUris(JwksEndpointPath)
                    .SetTokenEndpointUris(TokenEndpointPath)
                    .SetAuthorizationEndpointUris(AuthorizationEndpointPath)
                    .SetEndSessionEndpointUris(EndSessionEndpointPath);

                server.AllowClientCredentialsFlow();
                server.SetAccessTokenLifetime(AccessTokenLifetime);
                server.DisableAccessTokenEncryption();

                // FR-530: the code flow with PKCE (S256 only, always required), the query response mode, `prompt=create`.
                server.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
                server.SetIdentityTokenLifetime(IdentityTokenLifetime);
                server.SetAuthorizationCodeLifetime(AuthorizationCodeLifetime);
                server.RegisterPromptValues(AuthorizeEndpoints.PromptCreate);

                // FR-470: one answer for unknown and not-permitted scopes (ScopePermissionHandler); no scope in discovery.
                server.DisableScopeValidation();
                server.IgnoreScopePermissions();
                server.Configure(options =>
                {
                    options.Scopes.Clear();
                    options.CodeChallengeMethods.Clear();
                    options.CodeChallengeMethods.Add(AuthorizeRequestRules.CodeChallengeMethodS256);
                    options.ResponseModes.Clear();
                    options.ResponseModes.Add(AuthorizeRequestRules.ResponseModeQuery);
                });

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
                server.AddEventHandler(AuthorizeRequestHandler.Descriptor);
                server.AddEventHandler(EndSessionRequestHandler.Descriptor);
                server.AddEventHandler(AuthorizationCodeHandler.Descriptor);

                // FR-530: the authorize and end-session endpoints are answered by AuthorizeEndpoints once OpenIddict has
                // validated the request.
                var aspNetCore = server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
                if (allowPlainHttp)
                {
                    aspNetCore.DisableTransportSecurityRequirement();
                }
            });

        return services;
    }
}
