using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Markets;

/// <summary>Results the markets handlers share: a price data failure keeps its stage error code (§6).</summary>
internal static class MarketsResults
{
    public static StageHandlerResult Completed(string output) => new(StageHandlerOutcome.Completed) { Output = output };

    /// <summary>A failure with no code: the engine records <c>VALIDATION</c>.</summary>
    public static StageHandlerResult Failed(string message) => new(StageHandlerOutcome.Failed, message);

    public static StageHandlerResult Failed(PriceHistoryException e) =>
        new(StageHandlerOutcome.Failed, e.Message) { ErrorCode = e.ErrorCode };
}

/// <summary>
/// FR-422, §4.97: <c>markets.price-snapshot</c>. It reads the request's symbol's asset and its daily bars over the
/// <see cref="PriceSnapshotRules.LookbackDays"/> calendar days before the run's start through
/// <see cref="IPriceHistorySource"/> (one asset and one bars request), and completes with <c>price_snapshot</c>. A price
/// data failure fails the stage with its code (<c>MARKET_DATA_NOT_FOUND</c> or <c>MARKET_DATA_UNAVAILABLE</c>, which is
/// also what an unconfigured source gives, FR-419).
/// </summary>
public sealed class PriceSnapshotHandler(IMarketsInputsSource inputs, IPriceHistorySource source) : IStageHandler
{
    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            var json = await inputs.ReadArtifactAsync(context.RunId, MarketsArtifacts.ResearchRequest, cancellationToken).ConfigureAwait(false);
            if (json is null)
            {
                return MarketsResults.Failed("markets.price-snapshot: the run has no research_request.");
            }

            var request = ResearchRequest.Read(json);
            if (request.Symbol.Length == 0)
            {
                return MarketsResults.Failed("markets.price-snapshot: research_request names no symbol.");
            }

            if (await inputs.ReadRunStartAsync(context.RunId, cancellationToken).ConfigureAwait(false) is not { } started)
            {
                return MarketsResults.Failed("markets.price-snapshot: the run's start couldn't be read.");
            }

            var asset = await source.GetAssetAsync(request.Symbol, cancellationToken).ConfigureAwait(false);
            var bars = await source.GetDailyBarsAsync(request.Symbol, started.AddDays(-PriceSnapshotRules.LookbackDays), started, cancellationToken)
                .ConfigureAwait(false);
            return MarketsResults.Completed(PriceSnapshotRules.SnapshotJson(asset, bars, started));
        }
        catch (PriceHistoryException e)
        {
            return MarketsResults.Failed(e);
        }
        catch (FormatException e)
        {
            return MarketsResults.Failed("markets.price-snapshot: " + e.Message);
        }
    }
}
