using Microsoft.Extensions.DependencyInjection;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Platform.Apps;

/// <summary>FR-472 (1.0.0): the developer-app services of the API host.</summary>
public static class DeveloperAppServices
{
    /// <summary>OpenIddict's core managers only (no server), and <see cref="DeveloperAppStore"/>, for the API host, which
    /// creates, rotates and deletes the clients of developer apps.</summary>
    public static IServiceCollection AddTevrinDeveloperApps(this IServiceCollection services)
    {
        services.AddOpenIddict().AddCore(core => core.UseTevrinStore());
        services.AddScoped<DeveloperAppStore>();
        return services;
    }
}
