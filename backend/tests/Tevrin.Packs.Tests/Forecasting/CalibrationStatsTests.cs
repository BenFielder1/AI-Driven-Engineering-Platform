using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-416, §4.96: <c>forecasting.calibration-stats</c>, from the worked example. FR-621 (1.1.0): the
/// <c>calibration-stats</c> computation, each case checked against 0.9.0's code (<see cref="CalibrationStatsRules"/>, kept in
/// the tests as the oracle).</summary>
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

    /// <summary>The rule's run over <paramref name="runs"/> as a <c>from_runs</c> list, as the engine evaluates it.</summary>
    private static ComputeRuleResult Rule(IReadOnlyList<IReadOnlyList<RunOutcome>> runs)
    {
        var rule = (ComputeRule)ForecastingRuleHarness.Rule(ForecastingRules.CalibrationStats);
        IReadOnlyList<AggregateItem> items = [.. runs.Select((o, i) => new AggregateItem($"2026-01-01T09:00:{i % 60:00}Z", "{}") { Outcomes = o })];
        var inputs = DeclaredInputValues.Build(rule.Inputs!, new Dictionary<string, InputData> { ["runs"] = new InputData.Entries(items, ArtifactFormat.Json) });
        Assert.True(inputs.IsSuccess);
        return ComputeRuleEvaluator.Evaluate(rule, inputs.Value, null, null, Ct);
    }

    private static string Stats(IReadOnlyList<IReadOnlyList<RunOutcome>> runs)
    {
        var result = Rule(runs);
        Assert.True(result.State == ComputeState.Completed, result.Message);
        return result.Output!;
    }

    [Fact]
    public void FR416_the_worked_example_gives_the_expected_calibration_stats()
    {
        var stats = CalibrationStatsRules.Compute(Example());

        Assert.Equal((2, 1), (stats.Resolved, stats.Unresolved));
        Assert.Equal(0.093109m, stats.Desk.Unrounded);
        Assert.Equal(Expected, stats.ToJson());
        Assert.Equal(Expected, Stats(Example()));
    }

    [Fact]
    public void FR416_with_nothing_resolved_the_means_and_skill_are_null_and_there_are_no_buckets()
    {
        const string none = """{"resolved":0,"unresolved":2,"forecasters":{},"desk":{"n":0,"meanBrier":null},"market":{"n":0,"meanBrier":null},"skill":null,"buckets":[]}""";

        Assert.Equal(none, CalibrationStatsRules.Compute([[], []]).ToJson());
        Assert.Equal(none, Stats([[], []]));
    }

    [Fact]
    public void FR416_a_prediction_of_1_falls_in_the_last_bucket_and_a_zero_market_mean_gives_no_skill()
    {
        IReadOnlyList<IReadOnlyList<RunOutcome>> runs = [[Score(ForecastingMetrics.Desk, 1, 1.0), Score(ForecastingMetrics.Market, 1, 1.0)]];
        var stats = CalibrationStatsRules.Compute(runs);

        Assert.Null(stats.Skill);
        Assert.Equal(0.9m, Assert.Single(stats.Buckets).From);
        var rule = JsonNode.Parse(Stats(runs))!;
        Assert.Null(rule["skill"]);
        Assert.Equal("0.9", rule["buckets"]![0]!["from"]!.ToJsonString());
        Assert.Equal(stats.ToJson(), Stats(runs));
    }

    [Fact]
    public void FR416_FR621_the_rule_matches_0_9_0_on_varied_scores_an_extra_branch_and_unresolved_runs()
    {
        var random = new Random(416);
        var runs = Enumerable.Range(0, 60).Select(i => i % 7 == 0
            ? (IReadOnlyList<RunOutcome>)[]
            : [
                .. Resolved(i % 2, Math.Round(random.NextDouble(), 3), Math.Round(random.NextDouble(), 3),
                    Math.Round(random.NextDouble(), 3), Math.Round(random.NextDouble(), 3), Math.Round(random.NextDouble(), 3)),
                Score(ForecastingMetrics.Forecasters, i % 2, 0.5) with { Branch = "forecaster-extra" },
                Score(ForecastingMetrics.Forecasters, i % 2, 0.4) with { Branch = null },
            ]).ToList();

        Assert.Equal(CalibrationStatsRules.Compute(runs).ToJson(), Stats(runs));
    }

    [Fact]
    public void FR416_FR621_the_most_runs_a_from_runs_list_holds_stay_well_inside_a_computations_budget()
    {
        // RunsInputDefinition.MaxRuns (1,000) resolved forecasts, each with three forecasters, the desk and the market.
        var random = new Random(1000);
        var runs = Enumerable.Range(0, RunsInputDefinition.MaxRuns)
            .Select(i => Resolved(i % 2, Math.Round(random.NextDouble(), 3), Math.Round(random.NextDouble(), 3), 0.6, 0.55, 0.65))
            .ToList();

        var result = Rule(runs);

        Assert.True(result.State == ComputeState.Completed, result.Message);
        Assert.Equal(CalibrationStatsRules.Compute(runs).ToJson(), result.Output);
        Assert.True(result.Steps < Tevrin.Engine.Domain.Formulas.FormulaLimits.MaxSteps * 3 / 4, $"{result.Steps} steps");
    }

    [Fact]
    public void FR416_FR621_the_old_handler_name_runs_the_computation()
    {
        var registry = new Tevrin.Engine.Runtime.Pipelines.PipelineRegistry([new ForecastingPack()], [], Array.Empty<Tevrin.Engine.Runtime.Jobs.JobHandlerRegistration>());

        Assert.Equal(ForecastingRules.CalibrationStats, registry.Packs.Single().Aliases[ForecastingHandlerNames.CalibrationStats]);
        Assert.DoesNotContain(ForecastingHandlerNames.CalibrationStats, registry.Packs.Single().Handlers);
    }

    /// <summary>FR-416, FR-621: 0.9.0 read each score to 15 significant digits (G15); the rule rounds each sum of scores to 12
    /// places, which gives the same means. Desk predictions of 0.002 and 0.036 on a Yes score 0.996004 and 0.929296 (the
    /// second stored as 0.9292959999999999 in double), so the mean is exactly 0.96265 and rounds half up to 0.9627; summed
    /// as the stored doubles it would be 0.96264999999999995 and round to 0.9626.</summary>
    [Fact]
    public void FR416_FR621_the_means_match_0_9_0_at_a_rounding_boundary()
    {
        IReadOnlyList<IReadOnlyList<RunOutcome>> runs =
        [
            [Score(ForecastingMetrics.Desk, 1, 0.002), Score(ForecastingMetrics.Market, 1, 0.5)],
            [Score(ForecastingMetrics.Desk, 1, 0.036), Score(ForecastingMetrics.Market, 1, 0.5)],
        ];
        Assert.NotEqual(0.96265m, ((decimal)runs[0][0].Score + decimal.Parse(runs[1][0].Score.ToString("R", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture)) / 2);

        var rule = JsonNode.Parse(Stats(runs))!;

        Assert.Equal("0.9627", rule["desk"]!["meanBrier"]!.ToJsonString());
        Assert.Equal(CalibrationStatsRules.Compute(runs).ToJson(), Stats(runs));
    }
}
