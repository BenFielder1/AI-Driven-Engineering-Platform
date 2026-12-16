using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Forecasting;

/// <summary>§4.95: what one daily check decided: wait, record the metrics with <see cref="Value"/> (yes 1, no 0), or
/// settle void (record nothing).</summary>
public sealed record ResolveDecision(StageHandlerOutcome Outcome, MarketResolution? Resolution, double? Value);

/// <summary>
/// FR-415, §4.95: the pure resolution rules. Not closed, or closed with no resolution yet, waits. Yes or No records
/// <c>forecasters</c>, <c>desk</c> and <c>market</c> with value 1 or 0 and completes. Void (refunded, or settled at
/// 50/50) records nothing, outputs <c>{ resolution: void }</c> and completes.
/// </summary>
public static class ResolveRules
{
    public static ResolveDecision Decide(PredictionMarket market)
    {
        ArgumentNullException.ThrowIfNull(market);
        return (market.Closed, market.Resolution) switch
        {
            (true, MarketResolution.Yes) => new(StageHandlerOutcome.Completed, MarketResolution.Yes, 1),
            (true, MarketResolution.No) => new(StageHandlerOutcome.Completed, MarketResolution.No, 0),
            (true, MarketResolution.Void) => new(StageHandlerOutcome.Completed, MarketResolution.Void, null),
            _ => new(StageHandlerOutcome.Waiting, null, null),
        };
    }

    /// <summary>The observations a decision records: each declared metric not already current on the run
    /// (<paramref name="current"/>, FR-395), so a re-run check never supersedes a score with the same value.</summary>
    public static IReadOnlyList<OutcomeObservation> Observations(ResolveDecision decision, OutcomesFact? current, string slug)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.Value is not { } value)
        {
            return [];
        }

        var note = $"Market {slug} resolved {MarketSnapshotRules.Wire(decision.Resolution)}.";
        return [.. ForecastingMetrics.All
            .Where(m => current?.Has(m) != true)
            .Select(m => new OutcomeObservation(m, value) { Note = note })];
    }

    /// <summary>The <c>resolution</c> output: <c>{ resolution: yes | no | void }</c>.</summary>
    public static string OutputJson(MarketResolution resolution) =>
        MarketSnapshotRules.Write(w => w.WriteString("resolution", MarketSnapshotRules.Wire(resolution)));
}

/// <summary>
/// FR-415: <c>forecasting.resolve</c>, the repeating follow-up (<c>every: 1d, for: 400d</c>). Each check reads the market
/// once. While it's unresolved the check answers <c>Waiting</c> and the engine queues the next day's. A market data
/// failure fails that check only (with its stage error code); the next day's check stays due (FR-394). A run with no
/// <c>consensus</c> (vetoed at <c>snapshot</c>) completes its first check at once, with no market request.
/// </summary>
public sealed class ResolveHandler(IForecastingInputsSource inputs, IPredictionMarketSource source) : IStageHandler
{
    /// <summary>The message of a check on a run that never forecast (a vetoed run).</summary>
    public const string NoForecast = "The run made no forecast (it was vetoed), so there is nothing to resolve.";

    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            // A run with no consensus never forecast. Since D-0.9.0-30 the engine schedules no follow-ups for a vetoed run;
            // this stays as a defence, ending the check with no market request, no outcome and no output.
            if (await inputs.ReadArtifactAsync(context.RunId, ForecastingArtifacts.Consensus, cancellationToken).ConfigureAwait(false) is null)
            {
                return new StageHandlerResult(StageHandlerOutcome.Completed, NoForecast);
            }

            if (await ForecastingResults.MarketOfAsync(inputs, context.RunId, cancellationToken).ConfigureAwait(false) is not { } slug)
            {
                return ForecastingResults.Failed("forecasting.resolve: the run has no market.");
            }

            var market = await source.GetMarketAsync(slug, cancellationToken).ConfigureAwait(false);
            var decision = ResolveRules.Decide(market);
            if (decision.Outcome == StageHandlerOutcome.Waiting || decision.Resolution is not { } resolution)
            {
                return new StageHandlerResult(StageHandlerOutcome.Waiting, $"Market {market.Slug} hasn't resolved yet.");
            }

            return new StageHandlerResult(StageHandlerOutcome.Completed)
            {
                Output = ResolveRules.OutputJson(resolution),
                Outcomes = ResolveRules.Observations(decision, context.Facts.Get<OutcomesFact>(), market.Slug),
            };
        }
        catch (PredictionMarketException e)
        {
            return ForecastingResults.Failed(e);
        }
        catch (FormatException e)
        {
            return ForecastingResults.Failed("forecasting.resolve: " + e.Message);
        }
    }
}
