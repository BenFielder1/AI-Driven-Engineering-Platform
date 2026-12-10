using Microsoft.Extensions.DependencyInjection;
using Tevrin.Platform.Access;

namespace Tevrin.Platform.Consumer;

/// <summary>FR-489–FR-491 (1.0.0, M103): the platform services the consumer API host uses.</summary>
public static class ConsumerPlatformServices
{
    /// <summary>The app behind a token (<see cref="ConsumerApps"/>), the per-request access check
    /// (<see cref="IAppAccessReader"/>) and discovery (<see cref="ConsumerWorkflows"/>). No Data Protection and no OpenIddict
    /// managers (FR-502); discovery needs the pipeline registry (<c>AddPipelineRegistry</c>) for official packs and the
    /// user pack version cache it registers.</summary>
    public static IServiceCollection AddTevrinConsumerPlatform(this IServiceCollection services)
    {
        services.AddScoped<ConsumerApps>();
        services.AddScoped<ConsumerWorkflows>();
        services.AddTevrinAppAccessReader();
        return services;
    }
}
