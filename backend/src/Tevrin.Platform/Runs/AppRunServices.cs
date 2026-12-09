using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Platform.Apps;
using Tevrin.Platform.Live;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Runs;

/// <summary>FR-492–FR-500 (1.0.0, M103): the services of app runs.</summary>
public static class AppRunServices
{
    /// <summary>The app run reads, workspaces, the LLM binding and the idempotency sweep, for the API host (which also
    /// registers the engine's run starter and control with its job worker).</summary>
    public static IServiceCollection AddTevrinAppRuns(this IServiceCollection services)
    {
        services.TryAddScoped<AppRunQueries>();
        services.TryAddScoped<AppWorkspaces>();
        services.TryAddScoped<AppRunMaintenance>();
        services.TryAddScoped<AppLlmBindings>();
        services.TryAddSingleton<AppLlmProviders>();

        // FR-498: run and gate events in app workspaces record their webhook deliveries in the same transaction, whichever
        // host writes them (api or the consumer API); api sends them.
        services.TryAddSingleton<AppWebhookOutboxInterceptor>();
        services.ConfigureDbContext<TevrinDbContext>((sp, options) => options.AddInterceptors(sp.GetRequiredService<AppWebhookOutboxInterceptor>()));
        return services;
    }

    /// <summary>FR-498: the owner's webhook management, the sender, its job handlers (first attempts and the paused
    /// notice), for the API host only (it holds the Data Protection keys and the job worker). The host's sweep calls
    /// <see cref="AppWebhookDispatcher.DeliverDueAsync"/> and <see cref="AppWebhookDispatcher.PruneAsync"/>.</summary>
    public static IServiceCollection AddTevrinAppWebhooks(this IServiceCollection services)
    {
        services.TryAddScoped<AppWebhooks>();
        services.TryAddScoped<AppWebhookDispatcher>();
        services.AddJobHandler<AppWebhookDeliveryJobHandler>(PlatformJobTypes.AppWebhookDelivery);
        services.AddJobHandler<AppWebhookPausedNoticeJobHandler>(PlatformJobTypes.AppWebhookPausedNotice);
        return services;
    }

    /// <summary>
    /// FR-489, FR-492, FR-494, FR-499: what the consumer API needs to start and act on runs without running them: the run
    /// starter and control, the job queue's enqueuer only (the <c>stage.run</c> type is registered so the driver can be
    /// queued; no worker, no handler is ever resolved here: <c>api</c> runs the jobs), the database pack source, the version
    /// check and the live relay's <c>NOTIFY</c> publisher (replacing the no-op one). No Data Protection (FR-502).
    /// </summary>
    public static IServiceCollection AddTevrinConsumerRuns(this IServiceCollection services)
    {
        services.AddTevrinAppRuns();
        services.TryAddScoped<AppRunStarter>();
        services.TryAddScoped<PackVersionResolver>();
        services.TryAddScoped<IUserPackStore, UserPackStore>();
        services.TryAddSingleton<ArtifactSchemas>();
        services.TryAddScoped<PipelineRunStarter>();
        services.TryAddScoped<EngineRunControl>();
        services.TryAddSingleton<IJobPayloadSerializer, JsonJobPayloadSerializer>();
        services.AddSingleton(new JobHandlerRegistration(EngineJobTypes.StageRun, _ => throw new InvalidOperationException("The consumer API runs no jobs.")));
        services.TryAddSingleton(sp => new JobTypeRegistry(sp.GetServices<JobHandlerRegistration>()));
        services.TryAddScoped<JobEnqueuer>();
        services.Replace(ServiceDescriptor.Singleton<IProjectEventPublisher, PostgresLiveNotifier>());
        return services;
    }

    /// <summary>Job payloads in the same JSON as the API's (<see cref="TevrinJson"/>), so <c>api</c>'s worker reads them.</summary>
    private sealed class JsonJobPayloadSerializer : IJobPayloadSerializer
    {
        public string Serialize(object payload) => TevrinJson.Serialize(payload);
    }
}
