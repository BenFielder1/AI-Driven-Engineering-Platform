using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Security;

namespace Tevrin.Infrastructure.Persistence;

/// <summary>
/// FR-432: the slim persistence registration a host that only needs the database calls. It registers the
/// <see cref="TevrinDbContext"/> (and the engine's view of it), its save interceptors and the secret protector, and nothing
/// else: no Git, LLM, market data, catalog or backfill service. <see cref="DependencyInjection.AddTevrinInfrastructure"/>
/// calls it and adds the rest. The context, its migrations and the one migration bundle stay in this assembly.
/// </summary>
public static class PersistenceRegistration
{
    public static IServiceCollection AddTevrinPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddTevrinDatabase();

        // §8/§9: secrets at rest (Data Protection keys on the data volume).
        services.AddTevrinDataProtection(configuration);
        return services;
    }

    /// <summary>
    /// FR-477 (1.0.0): the context and its interceptors only, without Data Protection or the secret protector, for a host
    /// that must hold no Data Protection keys (<c>Tevrin.Auth</c>). Such a host never reads an encrypted column.
    /// </summary>
    public static IServiceCollection AddTevrinDatabase(this IServiceCollection services)
    {

        // The connection string is read when the context is first resolved (not at registration),
        // so tests and build-time OpenAPI generation can supply or omit it.
        services.AddDbContext<TevrinDbContext>((sp, options) =>
        {
            // FR-368: only ConnectionStrings:Tevrin (the pre-0.8.0 name stops the API at startup, Configuration.LegacyConfigNames).
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(DependencyInjection.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                // Design-time tools (`migrations add`, `migrations bundle` in the image build) need no connection;
                // the bundle receives it via --connection. At runtime a missing connection string is a config error.
                if (!EF.IsDesignTime)
                {
                    throw new InvalidOperationException(
                        $"Connection string 'ConnectionStrings:{DependencyInjection.ConnectionStringName}' is not configured.");
                }

                options.UseNpgsql(npgsql => npgsql.MigrationsHistoryTable(DependencyInjection.MigrationsHistoryTable));
            }
            else
            {
                options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(DependencyInjection.MigrationsHistoryTable));
            }

            options.UseSnakeCaseNamingConvention();

            // FR-46: committed project events are pushed live (the API replaces the no-op publisher).
            options.AddInterceptors(sp.GetRequiredService<ProjectEventPublishingInterceptor>());

            // FR-47 outbox: notification-worthy events queue their notification job in the same transaction.
            options.AddInterceptors(sp.GetRequiredService<NotificationOutboxInterceptor>());

            // §4.10: new projects get their first release version; version-scoped rows left unstamped get the current one.
            options.AddInterceptors(sp.GetRequiredService<ReleaseVersionStampingInterceptor>());

            // FR-292, FR-294: the project's pipeline run follows it, and new rows get their run (after the version stamping).
            options.AddInterceptors(sp.GetRequiredService<PipelineRunSyncInterceptor>());

            // §8: a span per stage execution once the save that closes it commits (after the run sync, which closes them).
            options.AddInterceptors(sp.GetRequiredService<StageExecutionTracingInterceptor>());
        });

        // D-0.7.0-20: the engine reaches its tables through the same scoped context (one unit of work).
        services.AddScoped<IEngineDbContext>(sp => sp.GetRequiredService<TevrinDbContext>());

        // The interceptors and what they need. The pipeline registry is optional: a host without packs syncs no runs.
        services.TryAddSingleton<IProjectEventPublisher, NullProjectEventPublisher>();
        services.TryAddSingleton<ProjectEventPublishingInterceptor>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<NotificationOutboxInterceptor>();
        services.TryAddSingleton<ReleaseVersionStampingInterceptor>();
        services.TryAddSingleton<StageExecutionTracingInterceptor>();
        services.TryAddSingleton(sp => new PipelineRunSyncInterceptor(sp.GetService<PipelineRegistryHost>(), sp.GetRequiredService<TimeProvider>()));
        return services;
    }
}
