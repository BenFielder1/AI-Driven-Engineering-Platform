namespace Tevrin.Packs.Forecasting;

/// <summary>
/// FR-407: what the forecasting guards and handlers read besides the engine's facts. A handler gets no artifacts, so the
/// host (<c>ForecastingPipelineRegistration</c>) supplies the run's artifacts from its stores, as the studio and careers
/// inputs sources do. (1.0.0: the run's start time was read for <c>forecasting.market-open</c>, now the
/// <c>market-open</c> rule, which declares <c>run</c>.)
/// </summary>
public interface IForecastingInputsSource
{
    /// <summary>The run's newest current plain version of <paramref name="artifactKey"/> (not a variant or follow-up output;
    /// not superseded, invalidated, rejected or corrupted), or <c>null</c> when it has none.</summary>
    Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken);
}
