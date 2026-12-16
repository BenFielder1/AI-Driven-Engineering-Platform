using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>A fake market source and inputs source for the handler and guard tests (no network, SPEC §8).</summary>
internal sealed class FakeMarkets(Func<string, PredictionMarket> read) : IPredictionMarketSource
{
    public List<string> Requests { get; } = [];

    public Task<PredictionMarket> GetMarketAsync(string market, CancellationToken cancellationToken)
    {
        Requests.Add(market);
        return Task.FromResult(read(market));
    }
}

internal sealed class FakeInputs(Dictionary<string, string> artifacts, DateTimeOffset? started = null) : IForecastingInputsSource
{
    /// <summary>The run's start, which a rule declaring <c>run</c> reads (<see cref="ForecastingRuleHarness"/>).</summary>
    public DateTimeOffset? Started => started;

    public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken) =>
        Task.FromResult(artifacts.GetValueOrDefault(artifactKey));
}

/// <summary>FR-411, §4.93: the snapshot and price handlers, and the <c>forecasting.market-open</c> veto (O1–O3), since
/// 1.0.0 the <c>market-open</c> rule (FR-518, invoked through <see cref="ForecastingRuleHarness"/>).</summary>
public class MarketSnapshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Started = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static StageHandlerContext Handler(string stage) => new(Guid.CreateVersion7(), Guid.CreateVersion7(), stage, FactBag.Empty);

    private static GuardContext Guard() => new(Guid.CreateVersion7(), Guid.CreateVersion7(), "snapshot", ApprovalMode.Autonomous, FactBag.Empty);

    private static IReadOnlyList<string> Open(PredictionMarket market) =>
        ForecastingRuleHarness.MarketOpen(MarketSnapshotRules.MarketJson(market), Started);

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void FR411_an_open_binary_market_ending_later_passes()
    {
        Assert.Empty(Open(S.Market(endDate: Started.AddDays(30))));
        Assert.Empty(Open(S.Market(endDate: Started.AddHours(24).AddMinutes(1))));
        Assert.Empty(Open(S.Market() with { EndDate = null }));
    }

    [Fact]
    public void FR411_O1_a_closed_market_is_vetoed()
    {
        Assert.Equal([$"O1: market {S.Slug} is closed"], Open(S.Market(closed: true)));
    }

    [Fact]
    public void FR411_O2_outcomes_other_than_yes_and_no_and_an_event_with_several_markets_are_vetoed()
    {
        Assert.Equal(
            [$"O2: market {S.Slug} has outcomes [Up, Down], not [Yes, No]"],
            Open(S.Market(outcomes: ["Up", "Down"])));
        Assert.Equal([$"O2: market {S.Slug} has outcomes [No, Yes], not [Yes, No]"], Open(S.Market(outcomes: ["No", "Yes"])));
        Assert.Equal([$"O2: event {S.EventSlug} has 4 markets; give a market slug"], Open(S.Event(4)));
    }

    [Fact]
    public void FR411_O3_a_market_ending_within_24_hours_of_the_run_start_is_vetoed()
    {
        Assert.Equal(
            [$"O3: market {S.Slug} ends 2026-12-02T10:00:00Z, within 24 hours of the run's start"],
            Open(S.Market(endDate: Started.AddHours(24))));
        Assert.Single(Open(S.Market(endDate: Started.AddDays(-3))));
    }

    /// <summary>§4.93 doesn't say what O3 does without an end date: it can't be within 24 hours, so O3 passes (the guide
    /// says so), and the stored market has <c>endDate: null</c>.</summary>
    [Fact]
    public void FR411_O3_passes_a_market_with_no_end_date()
    {
        var market = S.Market() with { EndDate = null };

        Assert.Contains("\"endDate\":null", MarketSnapshotRules.MarketJson(market), StringComparison.Ordinal);
        Assert.Null(MarketSnapshot.Read(MarketSnapshotRules.MarketJson(market)).EndDate);
        Assert.Empty(Open(market));
        Assert.Equal([$"O1: market {S.Slug} is closed"], Open(market with { Closed = true }));
    }

    [Fact]
    public void FR409_market_holds_no_price_and_market_price_holds_the_yes_price()
    {
        var market = MarketSnapshotRules.MarketJson(S.Market());
        var price = MarketSnapshotRules.PriceJson(S.Market(), Started);

        Assert.DoesNotContain("0.48", market, StringComparison.Ordinal);
        Assert.DoesNotContain("125000", market, StringComparison.Ordinal);
        Assert.Contains("\"rules\":\"This market resolves Yes if the Met Office records rain", market, StringComparison.Ordinal);
        Assert.Equal("""{"yesPrice":0.48,"volume":125000.5,"fetchedAt":"2026-12-01T10:00:00Z"}""", price);
    }

    [Fact]
    public async Task FR411_the_snapshot_reads_the_requested_market_and_the_veto_ends_a_closed_one()
    {
        var markets = new FakeMarkets(_ => S.Market(closed: true));
        var run = new Dictionary<string, string> { [ForecastingArtifacts.ForecastRequest] = S.Request("https://polymarket.com/market/" + S.Slug) };

        var snapshot = await new MarketSnapshotHandler(new FakeInputs(run), markets).ExecuteAsync(Handler("snapshot"), Ct);
        Assert.Equal(StageHandlerOutcome.Completed, snapshot.Outcome);
        Assert.Equal(["https://polymarket.com/market/" + S.Slug], markets.Requests);

        run[ForecastingArtifacts.Market] = snapshot.Output!;
        var veto = await ForecastingRuleHarness.Guard(ForecastingRules.MarketOpen, new FakeInputs(run, Started)).EvaluateAsync(Guard(), Ct);
        Assert.Equal([$"O1: market {S.Slug} is closed"], veto.Reasons);
        Assert.Equal(
            ["forecasting.market-open: the run's start couldn't be read."],
            (await ForecastingRuleHarness.Guard(ForecastingRules.MarketOpen, new FakeInputs(run)).EvaluateAsync(Guard(), Ct)).Reasons);
    }

    [Fact]
    public async Task FR411_the_price_stage_reads_the_snapshot_slug_once_and_stores_the_yes_price()
    {
        var markets = new FakeMarkets(_ => S.Market());
        var run = new Dictionary<string, string>
        {
            [ForecastingArtifacts.ForecastRequest] = S.Request("https://polymarket.com/event/london-weather"),
            [ForecastingArtifacts.Market] = MarketSnapshotRules.MarketJson(S.Market()),
        };

        var price = await new MarketPriceHandler(new FakeInputs(run), markets, new Clock(Started)).ExecuteAsync(Handler("price"), Ct);

        Assert.Equal(StageHandlerOutcome.Completed, price.Outcome);
        Assert.Equal(0.48m, MarketPrice.Read(price.Output).YesPrice);
        Assert.Equal([S.Slug], markets.Requests);
    }

    [Theory]
    [InlineData(MarketDataErrorCodes.NotFound)]
    [InlineData(MarketDataErrorCodes.Unavailable)]
    public async Task FR408_FR411_a_market_data_failure_fails_the_stage_with_its_code(string code)
    {
        var markets = new FakeMarkets(_ => throw new PredictionMarketException(code, "Polymarket said no."));
        var run = new Dictionary<string, string> { [ForecastingArtifacts.ForecastRequest] = S.Request() };

        var snapshot = await new MarketSnapshotHandler(new FakeInputs(run), markets).ExecuteAsync(Handler("snapshot"), Ct);
        var price = await new MarketPriceHandler(new FakeInputs(run), markets, TimeProvider.System).ExecuteAsync(Handler("price"), Ct);

        Assert.Equal((StageHandlerOutcome.Failed, code, "Polymarket said no."), (snapshot.Outcome, snapshot.ErrorCode, snapshot.Message));
        Assert.Equal((StageHandlerOutcome.Failed, code), (price.Outcome, price.ErrorCode));
    }

    [Fact]
    public async Task FR411_a_missing_request_fails_with_validation()
    {
        var failed = await new MarketSnapshotHandler(new FakeInputs([]), new FakeMarkets(_ => S.Market())).ExecuteAsync(Handler("snapshot"), Ct);

        Assert.Equal((StageHandlerOutcome.Failed, (string?)null), (failed.Outcome, failed.ErrorCode));
        Assert.Equal("forecasting.market-snapshot: the run has no forecast_request.", failed.Message);
    }
}
