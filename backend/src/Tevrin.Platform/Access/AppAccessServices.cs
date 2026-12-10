using Microsoft.Extensions.DependencyInjection;

namespace Tevrin.Platform.Access;

/// <summary>FR-486–FR-488, FR-523 (1.0.0, M102): the access services.</summary>
public static class AppAccessServices
{
    /// <summary>Access requests, removal, blocking and the publisher's view (<see cref="AppAccess"/>) and an app's secret
    /// values (<see cref="AppPackSecrets"/>), for the API host; and the per-request access check
    /// (<see cref="IAppAccessReader"/>), which the consumer API (M103) registers too. Needs OpenIddict's core managers
    /// and, for the secret values, Data Protection's secret protectors.</summary>
    public static IServiceCollection AddTevrinAppAccess(this IServiceCollection services)
    {
        services.AddScoped<AppAccess>();
        services.AddScoped<AppPackSecrets>();
        services.AddTevrinAppAccessReader();
        return services;
    }

    /// <summary>Only <see cref="IAppAccessReader"/> (no Data Protection, no OpenIddict): for the consumer API.</summary>
    public static IServiceCollection AddTevrinAppAccessReader(this IServiceCollection services)
    {
        services.AddScoped<IAppAccessReader, AppAccessReader>();
        return services;
    }
}
