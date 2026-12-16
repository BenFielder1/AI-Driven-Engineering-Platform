using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Outcomes;

/// <summary>
/// FR-373, FR-374, §4.83 (M75): declared outcomes on <c>fixture-outcomes</c>: the definition block, its validator codes
/// (<c>DEF_OUTCOME_TARGET</c>, <c>DEF_OUTCOME_KIND</c>, <c>DEF_OUTCOME_METRIC</c>), the canonical JSON and hash, the
/// definition DTO, and the pure recording rules (validation, the prediction at its path, the Brier score).
/// </summary>
public class DeclaredOutcomeTests
{
    private static readonly DateTimeOffset Now = new(2030, 12, 2, 6, 0, 0, TimeSpan.Zero);

    private static string Yaml => FlowFixturePack.Yaml(FlowFixturePack.Outcomes);

    private static PipelineDefinition Parse(string yaml)
    {
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    private static PipelineDefinition Definition => Parse(Yaml);

    private static List<(string Code, string Path)> OutcomeErrors(string find, string replace) =>
        Errors(Edit(find, replace, Yaml), FlowFixturePack.Catalog);

    private static string Hash(string yaml) => DefinitionHash.Compute(PipelineDefinitionLoader.Parse(yaml).Definition!);

    private const string InterviewTarget = "    target: { stage: assess }\n    prediction: { artifact: assessment, path: interviewProbability }\n";

    // ---- the definition (FR-373) ----

    [Fact]
    public void FR373_fixture_outcomes_loads_its_declared_outcomes_and_passes_the_validator()
    {
        var definition = Definition;

        Assert.Empty(Errors(Yaml, FlowFixturePack.Catalog));
        Assert.Equal(
            [
                ("interview", "Got an interview", (OutcomeScoreKind?)OutcomeScoreKind.ProbabilityBrier, "assess", (OutcomePredictionDefinition?)new OutcomePredictionDefinition("assessment", "interviewProbability")),
                ("salary", "Salary offered", OutcomeScoreKind.Number, "assess", null),
            ],
            definition.Outcomes.Select(o => (o.Metric, o.Title, o.Kind, o.TargetStage, o.Prediction)));
        Assert.Same(definition.Outcomes[1], definition.FindOutcome("salary"));
        Assert.Null(definition.FindOutcome("offer"));

        var registry = new PipelineRegistry([new FlowFixturePack(FlowFixturePack.Outcomes)], [], Array.Empty<JobHandlerRegistration>());
        Assert.Empty(registry.Errors.Select(e => e.Error.ToString()));
        Assert.True(registry.TryGet(FlowFixturePack.Outcomes, out var loaded));
        Assert.True(loaded.IsValid);
    }

    [Fact]
    public void FR373_outcomes_are_in_the_canonical_json_and_read_back_to_the_same_hash()
    {
        var json = DefinitionHash.CanonicalJson(Definition);

        Assert.Contains(
            "\"outcomes\":[{\"kind\":\"probability_brier\",\"metric\":\"interview\",\"prediction\":{\"artifact\":\"assessment\",\"path\":\"interviewProbability\"},\"target\":{\"stage\":\"assess\"},\"title\":\"Got an interview\"}",
            json,
            StringComparison.Ordinal);
        Assert.Equal(DefinitionHash.Compute(Definition), DefinitionHash.Compute(Parse(json)));

        var withoutSalary = Edit("  - metric: salary\n    title: Salary offered\n    kind: number\n    target: { stage: assess }\n", string.Empty, Yaml);
        Assert.NotEqual(Hash(Yaml), Hash(withoutSalary));
        Assert.NotEqual(Hash(Yaml), Hash(Edit("path: interviewProbability", "path: offerProbability", Yaml)));
    }

    [Fact]
    public void FR373_definitions_without_outcomes_hash_as_before()
    {
        using var stream = SdlcPack.OpenDefinition();
        using var reader = new StreamReader(stream);
        Assert.Equal(AgentBindingHashTests.SdlcHash, Hash(reader.ReadToEnd()));
        Assert.Equal(AgentBindingHashTests.MinimalHash, Hash(Minimal));
        Assert.Equal(AgentBindingHashTests.FixtureReviewHash, DefinitionHash.Compute(Fixtures.Load("fixture-review.pipeline.yaml")));
        Assert.Equal(AgentBindingHashTests.SdlcSketchHash, DefinitionHash.Compute(Fixtures.Load("sdlc-sketch.pipeline.yaml")));
        Assert.Equal(ScaleConstructDefinitionTests.QaHash, Hash(FlowFixturePack.Yaml(FlowFixturePack.Qa)));
        Assert.Equal(ScaleConstructDefinitionTests.CallSimHash, Hash(FlowFixturePack.Yaml(FlowFixturePack.CallSim)));
        Assert.Equal(ScaleConstructDefinitionTests.TrendsHash, Hash(FlowFixturePack.Yaml(FlowFixturePack.Trends)));
        Assert.Equal(ToolTierDefinitionTests.OnCallHash, Hash(FlowFixturePack.Yaml(FlowFixturePack.OnCall)));

        // An empty block is the same as none.
        Assert.Equal(Hash(Minimal), Hash(Minimal + "\noutcomes: []\n"));
        Assert.DoesNotContain("outcomes", DefinitionHash.CanonicalJson(Parse(Minimal)), StringComparison.Ordinal);
    }

    [Fact]
    public void FR396_a_handler_stage_with_a_json_output_is_now_a_target_FR373_amended()
    {
        // FR-396 amends FR-373: a handler stage with a JSON output (assessment) may be a target; the score is on its version.
        var errors = OutcomeErrors("    agent: { key: assessor, prompt: flow.outcome-assess }\n", $"    handler: {FlowFixturePack.QaTallyHandler}\n");

        Assert.DoesNotContain(errors, e => e.Code == DefinitionErrorCodes.OutcomeTarget);
    }

    [Fact]
    public void FR373_DEF_OUTCOME_TARGET_for_an_unknown_stage_a_missing_target_and_a_stage_without_an_output()
    {
        Assert.Equal(
            [(DefinitionErrorCodes.OutcomeTarget, "outcomes[1].target.stage")],
            OutcomeErrors("    kind: number\n    target: { stage: assess }\n", "    kind: number\n    target: { stage: nowhere }\n"));
        Assert.Contains(
            (DefinitionErrorCodes.Parse, "outcomes[1].target"),
            OutcomeErrors("    kind: number\n    target: { stage: assess }\n", "    kind: number\n"));
    }

    [Theory]
    [InlineData("fixture-qa", "score")]
    [InlineData("fixture-callsim", "call")]
    public void FR373_DEF_OUTCOME_TARGET_for_a_map_or_conversation_stage(string pipelineId, string stage)
    {
        // A map stage's outputs are items (or its reduce's), a conversation's has no agent run of its own: never a target.
        var yaml = FlowFixturePack.Yaml(pipelineId) + $"\noutcomes:\n  - {{ metric: rating, title: Rating, kind: number, target: {{ stage: {stage} }} }}\n";

        Assert.Equal([(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].target.stage")], Errors(yaml, FlowFixturePack.Catalog));
    }

    [Fact]
    public void FR373_DEF_OUTCOME_TARGET_when_the_prediction_artifact_isnt_the_target_stages_output()
    {
        Assert.Equal(
            [(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].prediction.artifact")],
            OutcomeErrors(InterviewTarget, "    target: { stage: assess }\n    prediction: { artifact: job, path: interviewProbability }\n"));
        Assert.Equal(
            [(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].prediction.artifact")],
            OutcomeErrors(InterviewTarget, "    target: { stage: scout }\n    prediction: { artifact: assessment, path: interviewProbability }\n"));
    }

    [Fact]
    public void FR373_DEF_OUTCOME_TARGET_for_a_markdown_prediction_artifact_or_a_bad_path()
    {
        Assert.Equal(
            [(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].prediction.artifact")],
            OutcomeErrors("assessment: { title: Assessment, format: json,", "assessment: { title: Assessment, format: markdown,"));
        Assert.Equal(
            [(DefinitionErrorCodes.OutcomeTarget, "outcomes[0].prediction.path")],
            OutcomeErrors("path: interviewProbability", "path: fit..interviewProbability"));
        Assert.Contains(
            (DefinitionErrorCodes.OutcomeTarget, "outcomes[0].prediction.path"),
            OutcomeErrors("{ artifact: assessment, path: interviewProbability }", "{ artifact: assessment }"));
    }

    [Fact]
    public void FR373_DEF_OUTCOME_KIND_brier_needs_a_prediction_and_number_refuses_one()
    {
        Assert.Equal(
            [(DefinitionErrorCodes.OutcomeKind, "outcomes[0].prediction")],
            OutcomeErrors(InterviewTarget, "    target: { stage: assess }\n"));
        Assert.Equal(
            [(DefinitionErrorCodes.OutcomeKind, "outcomes[1].prediction")],
            OutcomeErrors(
                "    kind: number\n    target: { stage: assess }\n",
                "    kind: number\n    target: { stage: assess }\n    prediction: { artifact: assessment, path: salary }\n"));
    }

    [Fact]
    public void FR373_DEF_OUTCOME_METRIC_for_a_repeated_missing_or_badly_named_metric()
    {
        Assert.Equal([(DefinitionErrorCodes.OutcomeMetric, "outcomes[1].metric")], OutcomeErrors("metric: salary", "metric: interview"));
        Assert.Equal([(DefinitionErrorCodes.OutcomeMetric, "outcomes[1].metric")], OutcomeErrors("metric: salary", "metric: Salary Offered"));
        Assert.Contains((DefinitionErrorCodes.OutcomeMetric, "outcomes[1].metric"), OutcomeErrors("  - metric: salary\n    title:", "  - title:"));
    }

    [Fact]
    public void FR373_kind_is_required_and_unknown_keys_and_kinds_are_parse_errors()
    {
        Assert.Contains((DefinitionErrorCodes.Parse, "outcomes[1].kind"), OutcomeErrors("    kind: number\n", string.Empty));
        Assert.Contains((DefinitionErrorCodes.Parse, "outcomes[1].kind"), OutcomeErrors("kind: number", "kind: percent"));
        Assert.Contains((DefinitionErrorCodes.Parse, "outcomes[1].owner"), OutcomeErrors("    kind: number\n", "    kind: number\n    owner: ben\n"));
        Assert.Contains((DefinitionErrorCodes.Parse, "outcomes[1].title"), OutcomeErrors("    title: Salary offered\n", string.Empty));
    }

    [Fact]
    public void FR373_the_three_codes_are_in_the_code_table()
    {
        Assert.Contains("DEF_OUTCOME_TARGET", DefinitionErrorCodes.All);
        Assert.Contains("DEF_OUTCOME_KIND", DefinitionErrorCodes.All);
        Assert.Contains("DEF_OUTCOME_METRIC", DefinitionErrorCodes.All);
    }

    [Fact]
    public void FR373_the_definition_dto_carries_the_outcomes()
    {
        var dto = PipelineDtoMapper.ToDefinitionDto(Definition, "hash", "flow");

        Assert.Equal(
            [
                new PipelineOutcomeDefinitionDto("interview", "Got an interview", OutcomeScoreKind.ProbabilityBrier, new PipelineOutcomeTargetDto("assess"), new PipelineOutcomePredictionDto("assessment", "interviewProbability")),
                new PipelineOutcomeDefinitionDto("salary", "Salary offered", OutcomeScoreKind.Number, new PipelineOutcomeTargetDto("assess"), null),
            ],
            dto.Outcomes);
        Assert.Empty(PipelineDtoMapper.ToDefinitionDto(Parse(Minimal), "hash", "fixture").Outcomes);
    }

    // ---- recording (FR-374, §4.83) ----

    [Fact]
    public void FR374_section_4_83_example_interview_1_scores_0_09_then_0_scores_0_49()
    {
        var interview = Definition.FindOutcome("interview")!;
        const string assessment = """{ "interviewProbability": 0.7, "offerProbability": 0.2 }""";

        var prediction = DeclaredOutcomeRules.Prediction(interview, assessment);

        Assert.True(prediction.IsSuccess);
        Assert.Equal(0.7, prediction.Value);
        Assert.Equal(0.09, DeclaredOutcomeRules.Score(interview, 1, prediction.Value), 10);
        Assert.Equal(0.49, DeclaredOutcomeRules.Score(interview, 0, prediction.Value), 10);
    }

    [Fact]
    public void FR374_a_number_outcome_has_no_prediction_and_scores_its_value()
    {
        var salary = Definition.FindOutcome("salary")!;

        var prediction = DeclaredOutcomeRules.Prediction(salary, "not json at all");

        Assert.True(prediction.IsSuccess);
        Assert.Null(prediction.Value);
        Assert.Equal(52000, DeclaredOutcomeRules.Score(salary, 52000, null));
    }

    [Theory]
    [InlineData("""{ "offerProbability": 0.2 }""")]
    [InlineData("""{ "interviewProbability": "high" }""")]
    [InlineData("""{ "interviewProbability": 1.2 }""")]
    [InlineData("""{ "interviewProbability": -0.1 }""")]
    [InlineData("""{ "interviewProbability": null }""")]
    [InlineData("not json")]
    [InlineData("[0.7]")]
    public void FR374_a_missing_or_out_of_range_prediction_is_OUTCOME_TARGET_MISSING(string assessment)
    {
        var prediction = DeclaredOutcomeRules.Prediction(Definition.FindOutcome("interview")!, assessment);

        Assert.True(prediction.IsFailure);
        Assert.Equal(EngineErrorCodes.OutcomeTargetMissing, prediction.Error!.Code);
        Assert.Equal("OUTCOME_TARGET_MISSING", prediction.Error.Code);
    }

    [Fact]
    public void FR374_the_prediction_path_is_dot_separated_and_indexes_arrays()
    {
        const string json = """{ "fit": { "probabilities": [0.1, { "interview": 0.35 }] } }""";

        Assert.Equal(0.35, DeclaredOutcomeRules.ValueAt(json, "fit.probabilities.1.interview"));
        Assert.Equal(0.1, DeclaredOutcomeRules.ValueAt(json, "fit.probabilities.0"));
        Assert.Null(DeclaredOutcomeRules.ValueAt(json, "fit.probabilities.2"));
        Assert.Null(DeclaredOutcomeRules.ValueAt(json, "fit"));
        Assert.Null(DeclaredOutcomeRules.ValueAt(json, "fit..probabilities"));
        Assert.False(DeclaredOutcomeRules.IsPath(""));
        Assert.False(DeclaredOutcomeRules.IsPath("a. b"));
        Assert.True(DeclaredOutcomeRules.IsPath("interviewProbability"));
    }

    [Fact]
    public void FR374_a_valid_record_takes_now_when_observedAt_is_left_out()
    {
        var observed = Now.AddDays(-3);

        var withTime = DeclaredOutcomeRules.Validate(Definition, new DeclaredOutcomeInput("interview", 1, observed, "Phone screen booked."), Now);
        var withoutTime = DeclaredOutcomeRules.Validate(Definition, new DeclaredOutcomeInput(" salary ", 48000, null, null), Now);

        Assert.True(withTime.IsSuccess);
        Assert.Equal(("interview", 1d, observed, "Phone screen booked."), (withTime.Value.Outcome.Metric, withTime.Value.Value, withTime.Value.ObservedAt, withTime.Value.Note));
        Assert.True(withoutTime.IsSuccess);
        Assert.Equal(("salary", 48000d, Now), (withoutTime.Value.Outcome.Metric, withoutTime.Value.Value, withoutTime.Value.ObservedAt));
    }

    [Theory]
    [InlineData("offer", 1d, "metric")]
    [InlineData(null, 1d, "metric")]
    [InlineData("interview", 0.5d, "value")]
    [InlineData("interview", 2d, "value")]
    [InlineData("interview", null, "value")]
    [InlineData("salary", double.NaN, "value")]
    public void FR374_an_undeclared_metric_or_a_brier_value_outside_0_and_1_is_VALIDATION(string? metric, double? value, string field)
    {
        var result = DeclaredOutcomeRules.Validate(Definition, new DeclaredOutcomeInput(metric, value, null, null), Now);

        Assert.True(result.IsFailure);
        Assert.Equal((EngineErrorCodes.Validation, field), (result.Error!.Code, result.Error.Field));
    }

    [Fact]
    public void FR374_a_pipeline_without_outcomes_and_an_overlong_note_are_VALIDATION()
    {
        var none = DeclaredOutcomeRules.Validate(Parse(Minimal), new DeclaredOutcomeInput("interview", 1, null, null), Now);
        var note = DeclaredOutcomeRules.Validate(Definition, new DeclaredOutcomeInput("interview", 1, null, new string('n', DeclaredOutcomeRules.NoteMaxLength + 1)), Now);

        Assert.Equal((EngineErrorCodes.Validation, "metric"), (none.Error!.Code, none.Error.Field));
        Assert.Contains("declares no outcomes", none.Error.Message, StringComparison.Ordinal);
        Assert.Equal((EngineErrorCodes.Validation, "note"), (note.Error!.Code, note.Error.Field));
    }

    [Fact]
    public void FR374_a_declared_score_is_stored_with_source_user_and_the_id()
    {
        var id = Guid.CreateVersion7();

        Assert.Equal($"user:{id}", DeclaredOutcomeRules.Source(id));
        Assert.Equal("user:unknown", DeclaredOutcomeRules.Source(null));
    }
}
