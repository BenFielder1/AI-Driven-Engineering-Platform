using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Forecasting;

/// <summary>Results of the forecasting desk's one compiled handler, <see cref="ResolveHandler"/>: a market data failure
/// keeps its stage error code (§6). (1.1.0, FR-621: the snapshot and price handlers became rules.)</summary>
internal static class ForecastingResults
{
    /// <summary>A failure with no code: the engine records <c>VALIDATION</c>.</summary>
    public static StageHandlerResult Failed(string message) => new(StageHandlerOutcome.Failed, message);

    public static StageHandlerResult Failed(PredictionMarketException e) =>
        new(StageHandlerOutcome.Failed, e.Message) { ErrorCode = e.ErrorCode };

    /// <summary>
    /// The market the run reads: the snapshot's own slug once <c>snapshot</c> has stored it (so later stages and checks
    /// make one request for that exact market, SPEC §8 rate), else the request's slug or URL. <c>null</c> when the run has
    /// neither.
    /// </summary>
    public static async Task<string?> MarketOfAsync(IForecastingInputsSource inputs, Guid runId, CancellationToken cancellationToken)
    {
        var snapshot = await inputs.ReadArtifactAsync(runId, ForecastingArtifacts.Market, cancellationToken).ConfigureAwait(false);
        if (snapshot is not null && MarketSnapshot.Read(snapshot) is { Slug.Length: > 0, EventMarkets: null or 1 } market)
        {
            return market.Slug;
        }

        var request = await inputs.ReadArtifactAsync(runId, ForecastingArtifacts.ForecastRequest, cancellationToken).ConfigureAwait(false);
        return request is null ? null : ForecastRequest.Read(request).Market is { Length: > 0 } named ? named : null;
    }
}
