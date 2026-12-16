using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>FR-422, §4.97: the price snapshot handler and the <c>markets.universe</c> veto (U1–U3), since 1.0.0 the
/// <c>universe</c> rule (FR-518, invoked through <see cref="MarketsRuleHarness"/>).</summary>
public class PriceSnapshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly Day0 = new(2030, 11, 1);

    private static IEnumerable<DailyBar> Closes(params decimal[] closes) =>
        closes.Select((c, i) => new DailyBar(Day0.AddDays(i), c, c, c, c, 100));

    private static JsonElement Snapshot(IEnumerable<DailyBar> bars, DateTimeOffset? at = null) =>
        JsonDocument.Parse(PriceSnapshotRules.SnapshotJson(S.Asset(), bars, at ?? S.Start)).RootElement.Clone();

    private static decimal? Num(JsonElement e, string p) => e.GetProperty(p).ValueKind == JsonValueKind.Null ? null : e.GetProperty(p).GetDecimal();

    [Fact]
    public void FR422_example_20_closes_rising_from_100_to_119_give_sma20_109_50_and_return20d_19_0()
    {
        var snapshot = Snapshot(Closes([.. Enumerable.Range(0, 20).Select(i => 100m + i)]));

        Assert.Equal(109.50m, Num(snapshot, "sma20"));
        Assert.Equal(19.0m, Num(snapshot, "return20d"));
        Assert.Equal((119m, "2030-11-20", 20), (Num(snapshot, "lastClose"), snapshot.GetProperty("asOf").GetString(), snapshot.GetProperty("barCount").GetInt32()));
        Assert.Null(Num(snapshot, "sma50"));
        Assert.Null(Num(snapshot, "pctFromSma50"));
        Assert.Null(Num(snapshot, "vol20"));
        Assert.Equal((119m, 100m), (Num(snapshot, "high52w"), Num(snapshot, "low52w")));
        Assert.Equal(8.7m, Num(snapshot, "pctFromSma20"));
        Assert.Equal(0m, Num(snapshot, "pctFrom52wHigh"));
    }

    [Fact]
    public void FR422_the_sample_history_gives_the_fields_the_flow_cites()
    {
        var snapshot = Snapshot(S.History);

        Assert.Equal(
            (100.00m, 93.49m, 93.29m, 7.0m, 7.2m, 7.4m, 100.5m, 92.65m, -0.5m, 60),
            (Num(snapshot, "lastClose"), Num(snapshot, "sma20"), Num(snapshot, "sma50"), Num(snapshot, "pctFromSma20"), Num(snapshot, "pctFromSma50"),
                Num(snapshot, "return20d"), Num(snapshot, "high52w"), Num(snapshot, "low52w"), Num(snapshot, "pctFrom52wHigh"), snapshot.GetProperty("barCount").GetInt32()));
        Assert.Equal("2030-12-02", snapshot.GetProperty("asOf").GetString());
        Assert.Equal(60, snapshot.GetProperty("bars").GetArrayLength());
    }

    [Fact]
    public void FR422_vol20_is_the_sample_deviation_of_20_log_returns_annualised_and_needs_21_bars()
    {
        // 20 log returns alternating +ln(1.01) and −ln(1.01): mean 0, sample sd = ln(1.01) × √(20/19).
        var closes = Enumerable.Range(0, 21).Select(i => i % 2 == 0 ? 100m : 101m).ToArray();
        var expected = Math.Round((decimal)(Math.Log(1.01) * Math.Sqrt(20.0 / 19) * Math.Sqrt(252) * 100), 1, MidpointRounding.AwayFromZero);

        Assert.Equal(expected, Num(Snapshot(Closes(closes)), "vol20"));
        Assert.Null(Num(Snapshot(Closes(closes[1..])), "vol20"));
    }

    [Fact]
    public void FR422_keeps_the_newest_252_bars_and_the_last_60_and_skips_a_session_still_trading()
    {
        var bars = Closes([.. Enumerable.Range(0, 300).Select(i => 50m + i)]).ToList();
        var lastDate = bars[^1].Date;
        var during = new DateTimeOffset(lastDate.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero);
        var after = new DateTimeOffset(lastDate.ToDateTime(new TimeOnly(21, 0)), TimeSpan.Zero);

        var closed = Snapshot(bars, after);
        var trading = Snapshot(bars, during);

        Assert.Equal((252, 349m, 98m), (closed.GetProperty("barCount").GetInt32(), Num(closed, "lastClose"), Num(closed, "low52w")));
        Assert.Equal(60, closed.GetProperty("bars").GetArrayLength());
        Assert.Equal(348m, Num(trading, "lastClose"));
    }

    [Theory]
    [InlineData(false, "us_equity", "U1: NVDA isn't tradable")]
    [InlineData(true, "crypto", "U1: NVDA is crypto, not a US equity or ETF")]
    public void FR422_U1_an_untradable_or_non_equity_asset_is_vetoed(bool tradable, string assetClass, string finding)
    {
        var snapshot = PriceSnapshotRules.SnapshotJson(S.Asset(tradable: tradable, assetClass: assetClass), S.History, S.Start);

        Assert.Equal([finding], MarketsRuleHarness.Universe(snapshot, S.DeskProfile));
    }

    [Fact]
    public void FR422_U2_a_restricted_symbol_and_U3_fewer_than_20_bars_are_vetoed()
    {
        var restricted = PriceSnapshotRules.SnapshotJson(S.Asset("GME"), S.History, S.Start);
        var short19 = S.Snapshot(bars: 19);

        Assert.Equal(["U2: GME is on the desk's restricted list"], MarketsRuleHarness.Universe(restricted, S.DeskProfile));
        Assert.Equal(["U3: NVDA has 19 daily bars; at least 20 are needed"], MarketsRuleHarness.Universe(short19, null));
        Assert.Empty(MarketsRuleHarness.Universe(S.Snapshot(bars: 20), S.DeskProfile));
    }

    [Fact]
    public async Task FR422_the_handler_reads_the_asset_and_380_days_of_bars_to_the_run_start_once_each()
    {
        var prices = new FakePrices();

        var result = await new PriceSnapshotHandler(new FakeInputs(Contexts.Run(), S.Start), prices).ExecuteAsync(Contexts.Handler("snapshot"), Ct);

        Assert.Equal(StageHandlerOutcome.Completed, result.Outcome);
        Assert.Equal(S.Snapshot(), result.Output);
        Assert.Equal(["asset NVDA", "bars NVDA 2029-11-17 2030-12-02"], prices.Requests);
    }

    [Theory]
    [InlineData(MarketDataErrorCodes.NotFound)]
    [InlineData(MarketDataErrorCodes.Unavailable)]
    public async Task FR419_FR422_a_source_failure_fails_the_stage_with_its_code(string code)
    {
        var prices = new FailingPrices(new PriceHistoryException(code, "Alpaca market data isn't configured."));

        var result = await new PriceSnapshotHandler(new FakeInputs(Contexts.Run(), S.Start), prices).ExecuteAsync(Contexts.Handler("snapshot"), Ct);

        Assert.Equal((StageHandlerOutcome.Failed, code, "Alpaca market data isn't configured."), (result.Outcome, result.ErrorCode, result.Message));
    }

    [Fact]
    public async Task FR422_the_universe_guard_reads_the_snapshot_and_the_pinned_desk_profile()
    {
        var run = Contexts.Run();
        run[MarketsArtifacts.PriceSnapshot] = PriceSnapshotRules.SnapshotJson(S.Asset("GME"), S.History, S.Start);

        var vetoed = await MarketsRuleHarness.Guard(MarketsRules.Universe, new FakeInputs(run)).EvaluateAsync(Contexts.Guard("snapshot"), Ct);
        var passed = await MarketsRuleHarness.Guard(MarketsRules.Universe, new FakeInputs(Contexts.Run())).EvaluateAsync(Contexts.Guard("snapshot"), Ct);

        Assert.False(vetoed.Ok);
        Assert.Equal(["U2: GME is on the desk's restricted list"], vetoed.Reasons);
        Assert.True(passed.Ok);
    }
}
