using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-299–FR-303: the generic API's services. The host also registers <see cref="Hosting.IRunAccessPolicy"/>,
/// <see cref="Hosting.IGateDecisionService"/>, <see cref="Hosting.IPipelineTransitionSource"/> and
/// <see cref="Hosting.IEngineProblems"/>, and may register <see cref="Hosting.IGateDetailsSource"/> and
/// <see cref="Hosting.IAgentRunDetailsSource"/> (FR-611, FR-612), then maps <see cref="PipelineEndpoints.MapPipelineEndpoints"/> and
/// <see cref="PipelineRunEndpoints.MapPipelineRunEndpoints"/>.
/// </summary>
public static class EngineApiServiceCollectionExtensions
{
    public static IServiceCollection AddTevrinEngineApi(this IServiceCollection services)
    {
        services.TryAddSingleton<PipelineDefinitionCache>();
        services.TryAddSingleton<Hosting.IRunActivityPolicy, Hosting.AllJobsCount>();
        services.TryAddScoped<PipelineDefinitionResolver>();
        services.TryAddScoped<PipelineRunReader>();
        services.TryAddScoped<PipelineRunOutcomes>();
        services.TryAddScoped<PipelineTimelineReader>();
        services.TryAddScoped<PipelineGateInbox>();
        services.TryAddScoped<PipelineGateDecisions>(); // FR-611: every way of deciding a gate
        services.TryAddScoped<PipelineAgentRunReader>(); // FR-612: a run's agent runs
        services.TryAddScoped<PipelineProjectReads>(); // FR-611, FR-612: reads across a project's runs
        return services;
    }
}
