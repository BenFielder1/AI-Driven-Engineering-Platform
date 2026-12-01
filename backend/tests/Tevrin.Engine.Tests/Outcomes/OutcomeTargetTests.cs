using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Outcomes;

/// <summary>
/// FR-395, FR-396, §4.86 (0.9.0, M78): the new outcome targets (fan-out, handler, variants) and their pure rules: the
/// validator's <c>DEF_OUTCOME_TARGET</c>, the branch labels, the per-branch scores (the §4.86 example), all branches
/// skipped, a handler target, a variants target, and a handler's outcome list checked as declared records.
/// </summary>
public class OutcomeTargetTests
{
    private static readonly DateTimeOffset Now = new(2030, 12, 2, 6, 0, 0, TimeSpan.Zero);

    private static readonly string[] Forecasters = ["forecaster-base-rate", "forecaster-trend", "forecaster-contrarian"];

    private const string HitOnForecast =
        "\noutcomes:\n  - metric: hit\n    title: Hit\n    kind: probability_brier\n    target: { stage: forecast }\n    prediction: { artifact: forecast, path: probability }\n";

    private static PipelineDefinition Load(string yaml)
    {
        var parsed = PipelineDefinitionLoader.ParseAndValidate(yaml, FlowFixturePack.Catalog);
        Assert.Empty(parsed.Errors.Select(e => $"{e.Code} {e.Path}"));
        return parsed.Definition!;
    }

    private static PipelineDefinition ForecastScored => Load(FlowFixturePack.Yaml(FlowFixturePack.Forecast) + HitOnForecast);

    private static string Forecast(double p) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{{\"probability\": {p}, \"basis\": \"fixture\"}}");

    // ---- the validator (FR-396) ----

    [Fact]
    public void FR396_a_fan_out_stage_is_a_target()
    {
        var definition = ForecastScored;

        Assert.Equal(OutcomeTargetKind.FanOut, DeclaredOutcomeTargets.KindOf(definition.FindStage("forecast")!, definition));
    }

    [Fact]
    public void FR396_a_variants_stage_is_a_target()
    {
        var yaml = FlowFixturePack.Yaml(FlowFixturePack.Variants)
            + "\noutcomes:\n  - { metric: clicks, title: Clicks, kind: number, target: { stage: headline } }\n";
        var definition = Load(yaml);

        Assert.Equal(OutcomeTargetKind.Variants, DeclaredOutcomeTargets.KindOf(definition.FindStage("headline")!, definition));
    }

    [Fact]
    public void FR396_a_handler_stage_with_a_json_output_is_a_target()
    {
        var yaml = FlowFixturePack.Yaml(FlowFixturePack.Recheck)
            + "\noutcomes:\n  - metric: hit\n    title: Hit\n    kind: probability_brier\n    target: { stage: forecast }\n    prediction: { artifact: forecast, path: p }\n";
        var definition = Load(yaml);

        Assert.Equal(OutcomeTargetKind.Handler, DeclaredOutcomeTargets.KindOf(definition.FindStage("forecast")!, definition));
    }

    [Fact]
    public void FR396_DEF_OUTCOME_TARGET_for_a_handler_stage_whose_output_isnt_json()
    {
        var yaml = Edit(
            "  forecast:   { title: Forecast, format: json,",
            "  forecast:   { title: Forecast, format: markdown,",
            FlowFixturePack.Yaml(FlowFixturePack.Recheck))
            + "\noutcomes:\n  - { metric: rating, title: Rating, kind: number, target: { stage: forecast } }\n";

        Assert.Equal([(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].target.stage")], Errors(yaml, FlowFixturePack.Catalog));
    }

    [Fact]
    public void FR396_DEF_OUTCOME_TARGET_for_a_parallel_group()
    {
        var yaml = FlowFixturePack.Yaml(FlowFixturePack.Parallel)
            + "\noutcomes:\n  - { metric: rating, title: Rating, kind: number, target: { stage: analysts } }\n";

        Assert.Equal([(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].target.stage")], Errors(yaml, FlowFixturePack.Catalog));
    }

    [Fact]
    public void FR396_a_stage_inside_a_parallel_branch_stays_a_target()
    {
        var yaml = FlowFixturePack.Yaml(FlowFixturePack.Parallel)
            + "\noutcomes:\n  - { metric: rating, title: Rating, kind: number, target: { stage: bull } }\n";

        Assert.Empty(Errors(yaml, FlowFixturePack.Catalog));
    }

    [Fact]
    public void FR395_FR396_fixture_scored_passes_the_validator_with_a_fan_out_and_a_handler_target()
    {
        var catalog = new PackCatalog
        {
            Handlers = ["scored.resolve"],
            JobTypes = ["scored.forecast-base-rate", "scored.forecast-trend", "scored.forecast-contrarian"],
        };
        var parsed = PipelineDefinitionLoader.ParseAndValidate(Fixtures.Read("fixture-scored.pipeline.yaml"), catalog);

        Assert.Empty(parsed.Errors.Select(e => $"{e.Code} {e.Path}"));
        var definition = parsed.Definition!;
        Assert.Equal(OutcomeTargetKind.FanOut, DeclaredOutcomeTargets.KindOf(definition.FindStage("forecast")!, definition));
        Assert.Equal(OutcomeTargetKind.Handler, DeclaredOutcomeTargets.KindOf(definition.FindStage("resolve")!, definition));
    }

    [Fact]
    public void FR396_DEF_OUTCOME_TARGET_for_a_follow_up_stage()
    {
        // A follow-up's outputs are labelled followup:<…> and come after completion, so they are never scored.
        var yaml = FlowFixturePack.Yaml(FlowFixturePack.Recheck)
            + "\noutcomes:\n  - { metric: rating, title: Rating, kind: number, target: { stage: check } }\n";

        Assert.Equal([(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].target.stage")], Errors(yaml, FlowFixturePack.Catalog));
    }

    [Fact]
    public void FR395_a_map_item_or_reduce_handler_that_returns_outcomes_is_VALIDATION()
    {
        Assert.Null(DeclaredOutcomeTargets.RefusedInMap(FlowFixturePack.QaTallyHandler, []));

        var refused = DeclaredOutcomeTargets.RefusedInMap(FlowFixturePack.QaTallyHandler, [new OutcomeObservation("hit", 1)]);

        Assert.Equal(EngineErrorCodes.Validation, refused!.Code);
        Assert.Contains("outcomes are recorded by top-level or follow-up handler stages", refused.Message, StringComparison.Ordinal);
    }

    // ---- branch labels (§4.86) ----

    [Fact]
    public void FR396_a_fan_out_branch_is_labelled_with_its_agent_key_and_a_count_branch_sample_n()
    {
        Assert.Equal(Forecasters, FanOutRules.Branches(ForecastScored.FindStage("forecast")!).Select(DeclaredOutcomeTargets.BranchLabel));
        Assert.Equal("sample-1", DeclaredOutcomeTargets.BranchLabel(new FanOutBranch(FanOutRules.CountLabel(1), null)));
        Assert.Equal("sample-10", DeclaredOutcomeTargets.BranchLabel(new FanOutBranch(FanOutRules.CountLabel(10), null)));
        Assert.Equal("stage:resolve", DeclaredOutcomeTargets.StageSource("resolve"));
    }

    // ---- scores (§4.86) ----

    [Fact]
    public void FR396_section_4_86_example_predictions_0_6_0_8_0_3_and_hit_1_store_0_16_0_04_0_49_each_with_its_agent_key()
    {
        var outcome = ForecastScored.FindOutcome("hit")!;
        var runs = Forecasters.Select(_ => Guid.CreateVersion7()).ToArray();
        OutcomeTargetCandidate[] candidates =
        [
            new(Forecasters[0], Forecast(0.6)) { AgentRunId = runs[0] },
            new(Forecasters[1], Forecast(0.8)) { AgentRunId = runs[1] },
            new(Forecasters[2], Forecast(0.3)) { AgentRunId = runs[2] },
        ];

        var scored = DeclaredOutcomeTargets.Score(outcome, OutcomeTargetKind.FanOut, 1, candidates);

        Assert.True(scored.IsSuccess);
        Assert.Equal(
            [(Forecasters[0], runs[0], 0.6, 0.16), (Forecasters[1], runs[1], 0.8, 0.04), (Forecasters[2], runs[2], 0.3, 0.49)],
            scored.Value.Select(s => (s.Branch!, s.AgentRunId!.Value, s.Prediction!.Value, Math.Round(s.Score, 10))));
        Assert.All(scored.Value, s => Assert.Null(s.ArtifactId));
    }

    [Fact]
    public void FR396_a_branch_without_a_current_output_or_a_prediction_is_skipped()
    {
        var outcome = ForecastScored.FindOutcome("hit")!;
        OutcomeTargetCandidate[] candidates =
        [
            new(Forecasters[0], Forecast(0.6)) { AgentRunId = Guid.CreateVersion7() },
            new(Forecasters[2], """{ "basis": "no probability" }""") { AgentRunId = Guid.CreateVersion7() },
        ];

        var scored = DeclaredOutcomeTargets.Score(outcome, OutcomeTargetKind.FanOut, 1, candidates);

        Assert.Equal([Forecasters[0]], scored.Value.Select(s => s.Branch));
    }

    [Fact]
    public void FR396_every_branch_skipped_gives_OUTCOME_TARGET_MISSING()
    {
        var outcome = ForecastScored.FindOutcome("hit")!;

        var none = DeclaredOutcomeTargets.Score(outcome, OutcomeTargetKind.FanOut, 1, []);
        var noPrediction = DeclaredOutcomeTargets.Score(
            outcome, OutcomeTargetKind.FanOut, 1, [new OutcomeTargetCandidate(Forecasters[0], """{ "probability": 1.5 }""")]);

        Assert.Equal(EngineErrorCodes.OutcomeTargetMissing, none.Error!.Code);
        Assert.Equal(EngineErrorCodes.OutcomeTargetMissing, noPrediction.Error!.Code);
    }

    [Fact]
    public void FR396_a_handler_target_with_prediction_0_5_and_hit_0_scores_0_25_on_the_output_artifact_version()
    {
        var outcome = new OutcomeDefinition("hit", "Hit", Domain.Entities.OutcomeScoreKind.ProbabilityBrier, "forecast")
        {
            Prediction = new OutcomePredictionDefinition("forecast", "p"),
        };
        var version = Guid.CreateVersion7();

        var scored = DeclaredOutcomeTargets.Score(
            outcome, OutcomeTargetKind.Handler, 0, [new OutcomeTargetCandidate(null, """{ "p": 0.5 }""") { ArtifactId = version }]);

        var only = Assert.Single(scored.Value);
        Assert.Equal((null, null, version, 0.5, 0.25), (only.Branch, only.AgentRunId, only.ArtifactId, only.Prediction, only.Score));
    }

    [Fact]
    public void FR396_a_variants_target_where_v2_was_selected_scores_v2s_prediction()
    {
        // The selected variant is promoted to the stage's plain output (with its producer), which is the one candidate.
        var outcome = new OutcomeDefinition("hit", "Hit", Domain.Entities.OutcomeScoreKind.ProbabilityBrier, "headline")
        {
            Prediction = new OutcomePredictionDefinition("headline", "p"),
        };
        var v2Producer = Guid.CreateVersion7();

        var scored = DeclaredOutcomeTargets.Score(
            outcome, OutcomeTargetKind.Variants, 1, [new OutcomeTargetCandidate("v2", """{ "p": 0.9 }""") { AgentRunId = v2Producer }]);

        var only = Assert.Single(scored.Value);
        Assert.Equal((null, (Guid?)v2Producer, 0.9), (only.Branch, only.AgentRunId, only.Prediction));
        Assert.Equal(0.01, only.Score, 10);
    }

    [Fact]
    public void FR396_a_single_target_without_an_output_gives_OUTCOME_TARGET_MISSING()
    {
        var outcome = ForecastScored.FindOutcome("hit")!;

        Assert.Equal(EngineErrorCodes.OutcomeTargetMissing, DeclaredOutcomeTargets.Score(outcome, OutcomeTargetKind.Agent, 1, []).Error!.Code);
    }

    // ---- a handler's outcomes (FR-395) ----

    [Fact]
    public void FR395_a_handlers_outcomes_are_checked_as_declared_records_and_observedAt_defaults_to_now()
    {
        var valid = DeclaredOutcomeTargets.ValidateObservations(ForecastScored, "resolve", [new OutcomeObservation("hit", 1) { Note = "Resolved yes" }], Now);

        var only = Assert.Single(valid.Value);
        Assert.Equal(("hit", 1.0, Now, "Resolved yes"), (only.Outcome.Metric, only.Value, only.ObservedAt, only.Note));
    }

    [Theory]
    [InlineData("miss", 1)]
    [InlineData("hit", 0.5)]
    public void FR395_an_undeclared_metric_or_a_bad_value_is_VALIDATION(string metric, double value)
    {
        var invalid = DeclaredOutcomeTargets.ValidateObservations(ForecastScored, "resolve", [new OutcomeObservation(metric, value)], Now);

        Assert.Equal(EngineErrorCodes.Validation, invalid.Error!.Code);
        Assert.Contains("Stage 'resolve'", invalid.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR395_a_metric_recorded_twice_in_one_result_is_VALIDATION()
    {
        var invalid = DeclaredOutcomeTargets.ValidateObservations(
            ForecastScored, "resolve", [new OutcomeObservation("hit", 1), new OutcomeObservation("hit", 0)], Now);

        Assert.Equal(EngineErrorCodes.Validation, invalid.Error!.Code);
    }

    [Fact]
    public void FR395_the_outcomes_fact_says_which_metrics_the_run_has()
    {
        var fact = new OutcomesFact([new CurrentOutcome("hit", Forecasters[0], 1, 0.16)]);

        Assert.True(fact.Has("hit"));
        Assert.False(fact.Has("return_5d"));
    }

    // ---- with_outcomes (FR-396) ----

    [Fact]
    public void FR396_with_outcomes_renders_a_branch_scores_branch_and_leaves_others_as_before()
    {
        var observed = new DateTimeOffset(2030, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var item = new AggregateItem("run 1", "content")
        {
            Outcomes = [new RunOutcome("hit", 1, 0.6, 0.16, observed) { Branch = Forecasters[0] }, new RunOutcome("salary", 50, null, 50, observed)],
        };

        var rendered = RunsInputRules.RenderList([item]);

        Assert.Contains($"- hit ({Forecasters[0]}): value 1, prediction 0.6, score 0.16", rendered, StringComparison.Ordinal);
        Assert.Contains("- salary: value 50, score 50", rendered, StringComparison.Ordinal);
    }
}
