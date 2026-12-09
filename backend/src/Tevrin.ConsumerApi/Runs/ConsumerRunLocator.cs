using Tevrin.ConsumerApi.Security;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Platform.Runs;

namespace Tevrin.ConsumerApi.Runs;

/// <summary>FR-490: a run's pack for §4.111 check 3: its slug when the run is in one of the app's workspaces.</summary>
public sealed class ConsumerRunLocator(AppRunQueries queries) : IConsumerRunLocator
{
    public Task<string?> FindPackSlugAsync(Guid appId, Guid runId, CancellationToken cancellationToken) =>
        queries.FindPackSlugAsync(appId, runId, cancellationToken);
}

/// <summary>App runs are engine runs: they have no SDLC state transitions, so the timeline reads none.</summary>
public sealed class NoSdlcTransitions : IPipelineTransitionSource
{
    public Task<IReadOnlyList<PipelineTransitionRow>> ListAsync(Guid pipelineRunId, TimelineWindow window, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PipelineTransitionRow>>([]);
}
