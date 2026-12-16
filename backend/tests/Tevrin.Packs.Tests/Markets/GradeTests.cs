using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>FR-425, FR-426, §4.100: <c>markets.record</c> (since 1.0.0 the <c>record</c> computation, FR-518, invoked
/// through <see cref="MarketsRuleHarness"/>) and the <c>markets.grade</c> follow-up.</summary>
public class GradeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Guid RunId = Guid.CreateVersion7();

    private static string Record() => MarketsRuleHarness.Record(S.Proposal, S.Snapshot(), S.Request(), RunId);

    /// <summary>Check day <paramref name="day"/> after the run's start (22:00 UTC, after that day's session).</summary>
    private static DateTimeOffset Day(int day) => S.Start.AddDays(day);

    private static Dictionary<string, string> Run() => new(Contexts.Run()) { [MarketsArtifacts.DecisionRecord] = Record() };

    private static async Task<StageHandlerResult> CheckAsync(int day, List<CurrentOutcome> recorded, FakePrices? prices = null)
    {
        var context = Contexts.Handler("grade", FactBag.Empty.With(new OutcomesFact([.. recorded])));
        var result = await new GradeHandler(new FakeInputs(Run()), prices ?? new FakePrices(), new Clock(Day(day))).ExecuteAsync(context, Ct);
        recorded.AddRange(result.Outcomes.Select(o => new CurrentOutcome(o.Metric, null, o.Value, o.Value)));
        return result;
    }

    [Fact]
    public void FR425_the_decision_record_holds_the_proposal_and_the_entry_close_and_date()
    {
        using var record = JsonDocument.Parse(Record());
        var root = record.RootElement;

        Assert.Equal(
            ("buy", "NVDA", 100.00m, "2030-12-02", 4m, 10m, 30, 0.65m, "The bull case answers the stretch.", RunId.ToString("D")),
            (root.GetProperty("action").GetString(), root.GetProperty("symbol").GetString(), root.GetProperty("entryClose").GetDecimal(),
                root.GetProperty("entryDate").GetString(), root.GetProperty("sizePct").GetDecimal(), root.GetProperty("stopPct").GetDecimal(),
                root.GetProperty("horizonDays").GetInt32(), root.GetProperty("upProbability").GetDecimal(), root.GetProperty("summary").GetString(),
                root.GetProperty("runId").GetString()));
    }

    [Fact]
    public async Task FR425_the_record_handler_reads_no_market_data()
    {
        var run = Contexts.Run();
        run[MarketsArtifacts.Proposal] = S.Proposal;
        var context = new StageHandlerContext(RunId, Guid.CreateVersion7(), "record", FactBag.Empty);

        var result = await MarketsRuleHarness.Handler(MarketsRules.Record, new FakeInputs(run)).ExecuteAsync(context, Ct);

        Assert.Equal((StageHandlerOutcome.Completed, Record()), (result.Outcome, result.Output));
    }

    /// <summary>§4.100's example, one bar per weekday from Tuesday 2030-12-03: 1.5 at bar 1 (day 1), −2.8 at bar 5 (day 7,
    /// a Monday) and 8.0 with direction 1 at bar 20 (day 28); weekend and in-between checks wait and record nothing.</summary>
    [Fact]
    public async Task FR426_example_records_each_return_once_as_reached_then_direction_and_completes()
    {
        var recorded = new List<CurrentOutcome>();
        var byDay = new Dictionary<int, StageHandlerResult>();
        for (var day = 1; day <= 28; day++)
        {
            byDay[day] = await CheckAsync(day, recorded);
        }

        Assert.Equal([(MarketsMetrics.Return1d, 1.5)], byDay[1].Outcomes.Select(o => (o.Metric, o.Value)));
        Assert.Equal([(MarketsMetrics.Return5d, -2.8)], byDay[7].Outcomes.Select(o => (o.Metric, o.Value)));
        Assert.Equal([(MarketsMetrics.Return20d, 8.0), (MarketsMetrics.Direction20d, 1.0)], byDay[28].Outcomes.Select(o => (o.Metric, o.Value)));
        Assert.All(byDay.Where(d => d.Key is not (1 or 7 or 28)), d => Assert.Empty(d.Value.Outcomes));
        Assert.All(byDay.Where(d => d.Key < 28), d => Assert.Equal(StageHandlerOutcome.Waiting, d.Value.Outcome));
        Assert.Equal(StageHandlerOutcome.Completed, byDay[28].Outcome);
        Assert.Equal(recorded.Count, recorded.Select(r => r.Metric).Distinct().Count());

        // Saturday 12-07 and Sunday 12-08 (days 5 and 6) see no new bar; the output still shows the bars so far.
        Assert.Equal("""{"barsAfterEntry":4,"returns":{"return_1d":1.50}}""", byDay[5].Output);
        Assert.Equal(byDay[5].Output, byDay[6].Output);
        Assert.Equal("""{"barsAfterEntry":20,"returns":{"return_1d":1.50,"return_5d":-2.80,"return_20d":8.00}}""", byDay[28].Output);
        Assert.Equal("NVDA closed 101.5 on 2030-12-03, against the entry close 100 on 2030-12-02.", byDay[1].Outcomes[0].Note);
    }

    /// <summary>D-0.9.0-30: a 10:1 split on bar 8. The source answers split-adjusted bars, so the entry bar reads 10.00;
    /// it is the basis, and the returns match §4.100's example instead of about −90%.</summary>
    [Fact]
    public void FR426_a_split_inside_the_20_bars_uses_the_adjusted_entry_bar_as_the_basis()
    {
        // From bar 8 the stock trades at a tenth of the price; adjusted for the split, the earlier bars (entry included)
        // read a tenth too, so the whole series the source answers after the split is the example's divided by 10.
        var adjusted = S.AllBars.Where(b => b.Date >= S.EntryDate).Select(b => b with { Close = b.Close / 10 }).ToList();
        var record = DecisionRecord.Read(Record());

        var decision = GradeRules.Decide(record, adjusted, null, Day(28));
        var unadjustedBasis = GradeRules.Decide(record, adjusted.Skip(1), null, Day(28));

        Assert.Equal(
            [(MarketsMetrics.Return1d, 1.5), (MarketsMetrics.Return5d, -2.8), (MarketsMetrics.Return20d, 8.0), (MarketsMetrics.Direction20d, 1.0)],
            decision.Outcomes.Select(o => (o.Metric, o.Value)));
        Assert.Equal(-89.2, unadjustedBasis.Outcomes.Single(o => o.Metric == MarketsMetrics.Return20d).Value);
    }

    /// <summary>FR-427: every check's output is version 1 under its own label, so the newest is the highest check number
    /// (check 10 sorts after check 9), then the latest stored.</summary>
    [Fact]
    public void FR427_the_newest_grade_is_the_highest_check_number()
    {
        var t = S.Start;
        GradeCheckOutput[] outputs =
        [
            new("followup:1d#9", t.AddDays(9), "nine"),
            new("followup:1d#10", t.AddDays(10), "ten"),
            new("followup:1d#2", t.AddDays(30), "two, stored late"),
            new(null, t.AddDays(40), "unlabelled"),
        ];

        Assert.Equal("ten", GradeRules.NewestCheck(outputs));
        Assert.Equal("ten, again", GradeRules.NewestCheck([.. outputs, new("followup:1d#10", t.AddDays(11), "ten, again")]));
        Assert.Null(GradeRules.NewestCheck([]));
    }

    [Fact]
    public void FR426_example_direction_20d_scores_0_1225_against_an_up_probability_of_0_65()
    {
        Assert.Equal(0.1225, Math.Round(OutcomeScoring.Brier(0.65, 1), 6));
    }

    [Fact]
    public async Task FR426_a_late_check_records_every_return_reached_at_once()
    {
        var result = await CheckAsync(8, []);

        Assert.Equal([MarketsMetrics.Return1d, MarketsMetrics.Return5d], result.Outcomes.Select(o => o.Metric));
        Assert.Equal(StageHandlerOutcome.Waiting, result.Outcome);
    }

    [Fact]
    public async Task FR426_a_source_failure_fails_that_check_only_with_its_code()
    {
        var context = Contexts.Handler("grade");
        var prices = new FailingPrices(new PriceHistoryException(MarketDataErrorCodes.Unavailable, "Alpaca timed out."));

        var result = await new GradeHandler(new FakeInputs(Run()), prices, new Clock(Day(1))).ExecuteAsync(context, Ct);

        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.Unavailable), (result.Outcome, result.ErrorCode));
        Assert.Empty(result.Outcomes);
    }

    [Fact]
    public async Task FR426_a_vetoed_run_with_no_decision_record_completes_its_first_check_with_no_request()
    {
        var prices = new FakePrices();

        var result = await new GradeHandler(new FakeInputs(Contexts.Run()), prices, new Clock(Day(1))).ExecuteAsync(Contexts.Handler("grade"), Ct);

        Assert.Equal((StageHandlerOutcome.Completed, GradeHandler.NoDecision), (result.Outcome, result.Message));
        Assert.Null(result.Output);
        Assert.Empty(result.Outcomes);
        Assert.Empty(prices.Requests);
    }

    [Fact]
    public async Task FR426_each_check_makes_one_bars_request_from_the_entry_date()
    {
        var prices = new FakePrices();

        await CheckAsync(3, [], prices);

        Assert.Equal(["bars NVDA 2030-12-02 2030-12-05"], prices.Requests);
    }
}
