namespace Tevrin.Packs.Markets;

/// <summary>
/// FR-418: what the markets guards and handlers read besides the engine's facts. A veto guard and a handler get no
/// artifacts, so the host (<c>MarketsPipelineRegistration</c>) supplies the run's artifacts (a project-scope key at the
/// version the run pinned) and start time from its stores, as the forecasting and studio inputs sources do.
/// </summary>
public interface IMarketsInputsSource
{
    /// <summary>The run's pinned version of a project-scope key (<c>desk_profile</c>, <c>portfolio</c>), else its newest
    /// current plain version of <paramref name="artifactKey"/> (not a variant or follow-up output; not superseded,
    /// invalidated, rejected or corrupted), or <c>null</c> when it has none.</summary>
    Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken);

    /// <summary>§4.97: when the run started, or <c>null</c> when it isn't found.</summary>
    Task<DateTimeOffset?> ReadRunStartAsync(Guid runId, CancellationToken cancellationToken);
}
