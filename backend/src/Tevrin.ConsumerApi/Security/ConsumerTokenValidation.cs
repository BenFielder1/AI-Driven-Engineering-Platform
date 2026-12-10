using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;
using Tevrin.ConsumerApi.Configuration;
using static OpenIddict.Validation.OpenIddictValidationEvents;

namespace Tevrin.ConsumerApi.Security;

/// <summary>
/// FR-489, SPEC §8.1: the consumer API accepts only the auth host's access tokens, validated locally with OpenIddict
/// Validation: issuer <c>Auth:Issuer</c>, audience <c>Auth:ConsumerAudience</c>, signing keys from the auth host's JWKS.
/// The discovery document and keys come from <c>Auth:MetadataAddress</c> (the private network where there is one,
/// <see cref="BackchannelHandler"/>). OpenIddict's configuration manager caches them and, when a token names a key id it
/// doesn't know, refreshes them before refusing the token (key rotation). Only the <c>Authorization: Bearer</c> header is
/// read (no form or query string token, so a token never lands in a URL or a log); there is no cookie scheme, no PAT
/// handler and no Data Protection (FR-502).
/// </summary>
public static class ConsumerTokenValidation
{
    /// <summary>The authentication scheme: OpenIddict Validation's.</summary>
    public const string Scheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;

    /// <param name="services">The host's services.</param>
    /// <param name="settings">The accepted settings (<see cref="ConsumerConfigurationRules.Settings"/>).</param>
    public static IServiceCollection AddConsumerTokenValidation(this IServiceCollection services, ConsumerTokenSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        services.AddSingleton(settings);
        services.AddAuthentication(Scheme);
        services.AddOpenIddict()
            .AddValidation(validation =>
            {
                validation.SetIssuer(settings.Issuer);
                validation.AddAudiences(settings.Audience);
                validation.Configure(options => options.ConfigurationEndpoint = settings.MetadataAddress);
                validation.AddEventHandler(BackchannelHandler.Descriptor);
                validation.UseSystemNetHttp();
                validation.UseAspNetCore()
                    .DisableAccessTokenExtractionFromBodyForm()
                    .DisableAccessTokenExtractionFromQueryString();
            });
        return services;
    }

    /// <summary>
    /// FR-489: sends the key set request to the metadata origin (<see cref="ConsumerConfigurationRules.Backchannel"/>): the
    /// discovery document names <c>jwks_uri</c> under the public issuer, which a host on the private network reaches
    /// over that network instead. Runs before the HTTP request is built.
    /// </summary>
    public sealed class BackchannelHandler(ConsumerTokenSettings settings) : IOpenIddictValidationHandler<PrepareJsonWebKeySetRequestContext>
    {
        public static OpenIddictValidationHandlerDescriptor Descriptor { get; } =
            OpenIddictValidationHandlerDescriptor.CreateBuilder<PrepareJsonWebKeySetRequestContext>()
                .UseSingletonHandler<BackchannelHandler>()
                .SetOrder(int.MinValue + 50_000)
                .SetType(OpenIddictValidationHandlerType.Custom)
                .Build();

        public ValueTask HandleAsync(PrepareJsonWebKeySetRequestContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (context.RemoteUri is { } remote)
            {
                context.RemoteUri = ConsumerConfigurationRules.Backchannel(remote, settings);
            }

            return ValueTask.CompletedTask;
        }
    }
}
