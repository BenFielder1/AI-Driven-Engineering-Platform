using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-415, §4.95: <c>forecasting.resolve</c>, the daily resolution check.</summary>
public class ResolveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static StageHandlerContext Check(OutcomesFact? scores = null) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), "resolve", scores is null ? FactBag.Empty : FactBag.Empty.With(scores));

    private static Dictionary<string, string> Run() => new()
    {
        [ForecastingArtifacts.ForecastRequest] = S.Request(),
        [ForecastingArtifacts.Market] = MarketSnapshotRules.MarketJson(S.Market()),
        [ForecastingArtifacts.Consensus] = S.ConsensusA,
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR415_a_vetoed_run_with_no_consensus_completes_its_check_with_no_market_request_outcome_or_output(bool closed)
    {
        var run = Run();
        run.Remove(ForecastingArtifacts.Consensus);
        run[ForecastingArtifacts.Market] = MarketSnapshotRules.MarketJson(closed ? S.Market(closed: true) : S.Event(4));
        var markets = new FakeMarkets(_ => S.Market(true, MarketResolution.Yes));

        var result = await new ResolveHandler(new FakeInputs(run), markets).ExecuteAsync(Check(), Ct);

        Assert.Equal((StageHandlerOutcome.Completed, ResolveHandler.NoForecast), (result.Outcome, result.Message));
        Assert.Null(result.Output);
        Assert.Empty(result.Outcomes);
        Assert.Empty(markets.Requests);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, MarketResolution.Yes)]
    public async Task FR415_not_closed_or_closed_without_a_resolution_waits_and_records_nothing(bool closed, MarketResolution? resolution)
    {
        var markets = new FakeMarkets(_ => S.Market(closed, resolution));

        var result = await new ResolveHandler(new FakeInputs(Run()), markets).ExecuteAsync(Check(), Ct);

        Assert.Equal(StageHandlerOutcome.Waiting, result.Outcome);
        Assert.Null(result.Output);
        Assert.Empty(result.Outcomes);
        Assert.Equal([S.Slug], markets.Requests);
    }

    [Theory]
    [InlineData(MarketResolution.Yes, 1, "yes")]
    [InlineData(MarketResolution.No, 0, "no")]
    public async Task FR415_yes_or_no_records_forecasters_desk_and_market_and_completes(MarketResolution resolution, double value, string wire)
    {
        var result = await new ResolveHandler(new FakeInputs(Run()), new FakeMarkets(_ => S.Market(true, resolution))).ExecuteAsync(Check(), Ct);

        Assert.Equal(StageHandlerOutcome.Completed, result.Outcome);
        Assert.Equal($$"""{"resolution":"{{wire}}"}""", result.Output);
        Assert.Equal(ForecastingMetrics.All, result.Outcomes.Select(o => o.Metric));
        Assert.All(result.Outcomes, o =>
        {
            Assert.Equal(value, o.Value);
            Assert.Equal($"Market {S.Slug} resolved {wire}.", o.Note);
        });
    }

    [Fact]
    public async Task FR415_void_records_nothing_notes_void_and_completes()
    {
        var result = await new ResolveHandler(new FakeInputs(Run()), new FakeMarkets(_ => S.Market(true, MarketResolution.Void))).ExecuteAsync(Check(), Ct);

        Assert.Equal((StageHandlerOutcome.Completed, """{"resolution":"void"}"""), (result.Outcome, result.Output));
        Assert.Empty(result.Outcomes);
    }

    [Fact]
    public async Task FR415_a_metric_already_current_is_not_recorded_again()
    {
        var scores = new OutcomesFact([new CurrentOutcome(ForecastingMetrics.Desk, null, 1, 0.139129)]);

        var result = await new ResolveHandler(new FakeInputs(Run()), new FakeMarkets(_ => S.Market(true, MarketResolution.Yes))).ExecuteAsync(Check(scores), Ct);

        Assert.Equal([ForecastingMetrics.Forecasters, ForecastingMetrics.Market], result.Outcomes.Select(o => o.Metric));
    }

    [Fact]
    public async Task FR415_a_data_failure_fails_that_check_only_with_its_code()
    {
        var markets = new FakeMarkets(_ => throw new PredictionMarketException(MarketDataErrorCodes.Unavailable, "Polymarket timed out."));

        var result = await new ResolveHandler(new FakeInputs(Run()), markets).ExecuteAsync(Check(), Ct);

        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.Unavailable), (result.Outcome, result.ErrorCode));
        Assert.Empty(result.Outcomes);
    }

    /// <summary>§4.95 example A, resolved Yes: the engine's Brier score of each recorded prediction.</summary>
    [Fact]
    public void FR415_example_A_resolved_yes_scores_the_forecasters_the_desk_and_the_market()
    {
        static double Brier(decimal prediction) => Math.Round(OutcomeScoring.Brier((double)prediction, 1), 6);

        Assert.Equal([0.1444, 0.2025, 0.0841], S.ExampleA.Select(Brier));
        Assert.Equal(0.139129, Brier(ForecastingRuleHarness.Combine(new([.. ForecastingAgents.Forecasters.Zip(S.ExampleA, (a, p) => new AggregateItem(a, S.Forecast(p)))]), S.YesPrice).Probability));
        Assert.Equal(0.2704, Brier(S.YesPrice));
    }
}
