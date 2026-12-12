using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-468, FR-474: the discovery document's endpoints are absolute URIs under the configured issuer
/// (<c>Auth:Issuer</c>), never the request's host. OpenIddict builds <c>token_endpoint</c> and <c>jwks_uri</c> from the
/// request's base URI (behind the platform edge that may be the internal host), so they (and, from FR-530,
/// <c>authorization_endpoint</c> and <c>end_session_endpoint</c>) are rebased onto the issuer here;
/// the endpoints themselves stay relative paths, so requests on any host still reach them. OpenIddict has no client
/// registration (SPEC §8.1), so <c>registration_endpoint</c> (<c>{issuer}connect/register</c>, served by
/// <see cref="RegistrationEndpoint"/>) is added here too.
/// </summary>
public sealed class RegistrationEndpointMetadataHandler : IOpenIddictServerHandler<HandleConfigurationRequestContext>
{
    public const string MetadataName = "registration_endpoint";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleConfigurationRequestContext>()
            .UseSingletonHandler<RegistrationEndpointMetadataHandler>()
            .SetOrder(OpenIddictServerHandlers.Discovery.AttachEndpoints.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(HandleConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Issuer is not { } issuer)
        {
            return ValueTask.CompletedTask;
        }

        context.TokenEndpoint = Rebase(issuer, context.BaseUri, context.TokenEndpoint);
        context.JsonWebKeySetEndpoint = Rebase(issuer, context.BaseUri, context.JsonWebKeySetEndpoint);
        context.AuthorizationEndpoint = Rebase(issuer, context.BaseUri, context.AuthorizationEndpoint);
        context.EndSessionEndpoint = Rebase(issuer, context.BaseUri, context.EndSessionEndpoint);
        context.Metadata[MetadataName] = Rebase(issuer, null, new Uri(AuthServerSetup.RegistrationEndpointPath, UriKind.Relative))!.AbsoluteUri;
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// <paramref name="endpoint"/> moved from the request's <paramref name="baseUri"/> onto <paramref name="issuer"/>
    /// (<c>http://10.0.0.5:8080/connect/token</c> → <c>https://auth.tevrin.dev/connect/token</c>); <c>null</c> stays
    /// <c>null</c>. An endpoint outside the base URI keeps only its path.
    /// </summary>
    public static Uri? Rebase(Uri issuer, Uri? baseUri, Uri? endpoint)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        if (endpoint is null)
        {
            return null;
        }

        var relative = endpoint.IsAbsoluteUri
            ? baseUri is not null && baseUri.IsBaseOf(endpoint)
                ? baseUri.MakeRelativeUri(endpoint).OriginalString
                : endpoint.AbsolutePath.TrimStart('/')
            : endpoint.OriginalString.TrimStart('/');
        var root = issuer.AbsoluteUri.EndsWith('/') ? issuer : new Uri(issuer.AbsoluteUri + "/");
        return new Uri(root, relative);
    }
}
