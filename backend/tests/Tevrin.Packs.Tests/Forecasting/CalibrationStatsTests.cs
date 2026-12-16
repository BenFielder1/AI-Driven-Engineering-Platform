using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-416, §4.96: <c>forecasting.calibration-stats</c>, from the worked example.</summary>
public class CalibrationStatsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Observed = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A resolved run's scores as the engine stores them (FR-396: one forecasters row per branch).</summary>
    private static IReadOnlyList<RunOutcome> Resolved(double hit, double desk, double market, params double[] forecasters) =>
    [
        .. ForecastingAgents.Forecasters.Zip(forecasters, (agent, p) => Score(ForecastingMetrics.Forecasters, hit, p) with { Branch = agent }),
        Score(ForecastingMetrics.Desk, hit, desk),
        Score(ForecastingMetrics.Market, hit, market),
    ];

    private static RunOutcome Score(string metric, double hit, double prediction) =>
        new(metric, hit, prediction, OutcomeScoring.Brier(prediction, hit), Observed);

    /// <summary>§4.96: run A (§4.94 example A, resolved Yes), run B (resolved No) and run C (unresolved).</summary>
    private static IReadOnlyList<IReadOnlyList<RunOutcome>> Example() =>
    [
        Resolved(1, 0.627, 0.48, 0.62, 0.55, 0.71),
        Resolved(0, 0.217, 0.30, 0.20, 0.35, 0.10),
        [],
    ];

    private const string Expected = S.CalibrationStatsExpected;

    [Fact]
    public void FR416_the_worked_example_gives_the_expected_calibration_stats()
    {
        var stats = CalibrationStatsRules.Compute(Example());

        Assert.Equal((2, 1), (stats.Resolved, stats.Unresolved));
        Assert.Equal(0.093109m, stats.Desk.Unrounded);
        Assert.Equal(Expected, stats.ToJson());
    }

    [Fact]
    public void FR416_with_nothing_resolved_the_means_and_skill_are_null_and_there_are_no_buckets()
    {
        var stats = CalibrationStatsRules.Compute([[], []]);

        Assert.Equal(
            """{"resolved":0,"unresolved":2,"forecasters":{},"desk":{"n":0,"meanBrier":null},"market":{"n":0,"meanBrier":null},"skill":null,"buckets":[]}""",
            stats.ToJson());
    }

    [Fact]
    public void FR416_a_prediction_of_1_falls_in_the_last_bucket_and_a_zero_market_mean_gives_no_skill()
    {
        var stats = CalibrationStatsRules.Compute([[Score(ForecastingMetrics.Desk, 1, 1.0), Score(ForecastingMetrics.Market, 1, 1.0)]]);

        Assert.Null(stats.Skill);
        Assert.Equal(0.9m, Assert.Single(stats.Buckets).From);
    }

    [Fact]
    public async Task FR416_the_handler_reads_the_from_runs_consensus_list_with_outcomes()
    {
        var input = new RunsInputDefinition(ForecastingPack.ForecastPipelineId, ForecastingArtifacts.Consensus, "400d") { WithOutcomes = true };
        var items = Example().Select((o, i) => new AggregateItem($"2026-0{i + 1}-01T09:00:00Z", "{}") { Outcomes = o }).ToList();
        var fact = new RunsInputFact([new RunsInputList(input, "CONSENSUS_RUNS", items)]);
        var context = new StageHandlerContext(Guid.CreateVersion7(), Guid.CreateVersion7(), "stats", FactBag.Empty.With(fact));

        var done = await new CalibrationStatsHandler().ExecuteAsync(context, Ct);
        Assert.Equal((StageHandlerOutcome.Completed, Expected), (done.Outcome, done.Output));

        var missing = await new CalibrationStatsHandler().ExecuteAsync(context with { Facts = FactBag.Empty }, Ct);
        Assert.Equal("forecasting.calibration-stats: the stage has no consensus list.", missing.Message);
    }
}
