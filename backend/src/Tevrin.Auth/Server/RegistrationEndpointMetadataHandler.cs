using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>FR-468, FR-474: OpenIddict has no client registration (SPEC §8.1), so the discovery document's
/// <c>registration_endpoint</c> is added here: <c>{issuer}connect/register</c>, served by <see cref="RegistrationEndpoint"/>.</summary>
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
        if (context.Issuer is { } issuer)
        {
            context.Metadata[MetadataName] = new Uri(issuer, AuthServerSetup.RegistrationEndpointPath).AbsoluteUri;
        }

        return ValueTask.CompletedTask;
    }
}
