using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.EntityFrameworkCore.Models;

namespace Tevrin.Infrastructure.Persistence;

/// <summary>
/// FR-471, SPEC §8.1, D-1.0.0-17: OpenIddict's entities in <see cref="TevrinDbContext"/>, with <see cref="Guid"/> keys.
/// OpenIddict names its own tables (<c>OpenIddictApplications</c>, …), which the snake_case convention doesn't rename,
/// so the table names are set here; the columns follow the convention (<c>client_id</c>, <c>creation_date</c>).
/// </summary>
public static class OpenIddictModel
{
    public const string ApplicationsTable = "openiddict_applications";
    public const string AuthorizationsTable = "openiddict_authorizations";
    public const string ScopesTable = "openiddict_scopes";
    public const string TokensTable = "openiddict_tokens";

    /// <summary>Adds the four OpenIddict entities and names their tables.</summary>
    public static ModelBuilder UseTevrinOpenIddict(this ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseOpenIddict<Guid>();
        builder.Entity<OpenIddictEntityFrameworkCoreApplication<Guid>>().ToTable(ApplicationsTable);
        builder.Entity<OpenIddictEntityFrameworkCoreAuthorization<Guid>>().ToTable(AuthorizationsTable);
        builder.Entity<OpenIddictEntityFrameworkCoreScope<Guid>>().ToTable(ScopesTable);
        builder.Entity<OpenIddictEntityFrameworkCoreToken<Guid>>().ToTable(TokensTable);
        return builder;
    }

    /// <summary>OpenIddict's core managers on <see cref="TevrinDbContext"/> with <see cref="Guid"/> keys: the auth host
    /// (FR-468) and the API (developer apps, FR-472) use the same store.</summary>
    public static OpenIddictCoreBuilder UseTevrinStore(this OpenIddictCoreBuilder core)
    {
        ArgumentNullException.ThrowIfNull(core);
        core.UseEntityFrameworkCore()
            .UseDbContext<TevrinDbContext>()
            .ReplaceDefaultEntities<Guid>();
        return core;
    }

    /// <summary>FR-472 (1.0.0): OpenIddict's core managers only (no server), and <see cref="Apps.DeveloperAppStore"/>,
    /// for the API host, which creates, rotates and deletes the clients of developer apps.</summary>
    public static IServiceCollection AddTevrinDeveloperApps(this IServiceCollection services)
    {
        services.AddOpenIddict().AddCore(core => core.UseTevrinStore());
        services.AddScoped<Apps.DeveloperAppStore>();
        return services;
    }
}
