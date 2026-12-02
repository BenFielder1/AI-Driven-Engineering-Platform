using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Forecasting;

/// <summary>Results the forecasting handlers share: a market data failure keeps its stage error code (§6).</summary>
internal static class ForecastingResults
{
    public static StageHandlerResult Completed(string output) => new(StageHandlerOutcome.Completed) { Output = output };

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

/// <summary>
/// FR-411, §4.93: <c>forecasting.market-snapshot</c>. It reads the request's market through
/// <see cref="IPredictionMarketSource"/> and completes with the <c>market</c> artifact (no price). A market data failure
/// fails the stage with its code (<c>MARKET_DATA_NOT_FOUND</c> or <c>MARKET_DATA_UNAVAILABLE</c>).
/// </summary>
public sealed class MarketSnapshotHandler(IForecastingInputsSource inputs, IPredictionMarketSource source) : IStageHandler
{
    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            var json = await inputs.ReadArtifactAsync(context.RunId, ForecastingArtifacts.ForecastRequest, cancellationToken).ConfigureAwait(false);
            if (json is null)
            {
                return ForecastingResults.Failed("forecasting.market-snapshot: the run has no forecast_request.");
            }

            var request = ForecastRequest.Read(json);
            if (request.Market.Length == 0)
            {
                return ForecastingResults.Failed("forecasting.market-snapshot: forecast_request names no market.");
            }

            var market = await source.GetMarketAsync(request.Market, cancellationToken).ConfigureAwait(false);
            return ForecastingResults.Completed(MarketSnapshotRules.MarketJson(market));
        }
        catch (PredictionMarketException e)
        {
            return ForecastingResults.Failed(e);
        }
        catch (FormatException e)
        {
            return ForecastingResults.Failed("forecasting.market-snapshot: " + e.Message);
        }
    }
}

/// <summary>
/// FR-410, FR-411, §4.93: <c>forecasting.market-price</c>. It reads the market again and completes with
/// <c>market_price</c> (<c>{ yesPrice, volume, fetchedAt }</c>, <paramref name="time"/>'s now). It's its own stage so the
/// price is its own artifact, which the forecasters never get (FR-413).
/// </summary>
public sealed class MarketPriceHandler(IForecastingInputsSource inputs, IPredictionMarketSource source, TimeProvider time) : IStageHandler
{
    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            if (await ForecastingResults.MarketOfAsync(inputs, context.RunId, cancellationToken).ConfigureAwait(false) is not { } slug)
            {
                return ForecastingResults.Failed("forecasting.market-price: the run has no market.");
            }

            var market = await source.GetMarketAsync(slug, cancellationToken).ConfigureAwait(false);
            return ForecastingResults.Completed(MarketSnapshotRules.PriceJson(market, time.GetUtcNow()));
        }
        catch (PredictionMarketException e)
        {
            return ForecastingResults.Failed(e);
        }
        catch (FormatException e)
        {
            return ForecastingResults.Failed("forecasting.market-price: " + e.Message);
        }
    }
}

/// <summary>
/// FR-411, §4.93: <c>forecasting.market-open</c>, the veto on <c>snapshot</c>. A veto guard gets no stage facts, so it
/// reads the run's <c>market</c> and start time through the inputs source; any O1–O3 finding ends the run <c>vetoed</c>
/// before an agent runs.
/// </summary>
public sealed class MarketOpenGuard(IForecastingInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var json = await inputs.ReadArtifactAsync(context.RunId, ForecastingArtifacts.Market, cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            return GuardResult.Fail("forecasting.market-open: the run has no market.");
        }

        if (await inputs.ReadRunStartAsync(context, cancellationToken).ConfigureAwait(false) is not { } started)
        {
            return GuardResult.Fail("forecasting.market-open: the run's start couldn't be read.");
        }

        try
        {
            var findings = MarketSnapshotRules.Open(MarketSnapshot.Read(json), started);
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("forecasting.market-open: " + e.Message);
        }
    }
}
