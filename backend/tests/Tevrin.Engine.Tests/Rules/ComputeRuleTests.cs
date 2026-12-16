using System.Text.Json;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Packs.Careers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-515 (1.0.0 M95, §4.120): computations. The careers fit score written as a <c>compute</c> rule writes the same bytes as
/// <see cref="FitScoreOracle090"/> (0.9.0's <c>FitRules.Score</c>) for 0.9.0 §4.79's examples A and B; <c>fail_when</c>,
/// <c>wait_when</c> and outcomes; the stored ordered-list form and its export (D-1.0.0-56); <c>compute:</c> and
/// <c>fetch:</c> in a definition.
/// </summary>
public sealed class ComputeRuleTests
{
    /// <summary>§4.79's fit score as a computation (musts weigh 3, nices 1; met 1, partial 0.5; a missing must caps the band
    /// at weak).</summary>
    public const string FitScoreYaml = """
        key: fit-score
        type: compute
        inputs:
          job: { artifact: job_posting }
          assessment: { artifact: fit_assessment }
        let:
          reqs: 'job.requirements.map(r, {"id": r.id, "must": r.kind == "must", "level": first(assessment.matches.filter(m, m.requirementId == r.id).map(m, m.match))})'
          weights: 'sum(reqs.map(r, r.must ? 3 : 1))'
          total: 'sum(reqs.map(r, (r.must ? 3 : 1) * (r.level == "met" ? 1 : r.level == "partial" ? 0.5 : 0)))'
          score: 'weights == 0 ? 0 : round(100 * total / weights)'
          must_missing: 'reqs.filter(r, r.must && r.level != "met" && r.level != "partial").map(r, r.id)'
          banded: 'score >= 75 ? "strong" : score >= 60 ? "good" : score >= 40 ? "weak" : "poor"'
        output:
          value:
            score: score
            band: 'size(must_missing) > 0 && (banded == "strong" || banded == "good") ? "weak" : banded'
            counts:
              met: 'size(reqs.filter(r, r.level == "met"))'
              partial: 'size(reqs.filter(r, r.level == "partial"))'
              missing: 'size(reqs.filter(r, r.level != "met" && r.level != "partial"))'
            mustMissing: must_missing
            dealBreakersHit: 'assessment.dealBreakersHit == null ? [] : assessment.dealBreakersHit.map(d, {"rule": d.rule, "reason": d.reason})'
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static T Parse<T>(string yaml, RuleOrigin origin = RuleOrigin.User)
        where T : RuleDefinition
    {
        var (json, problem) = PackYaml.Read(yaml);
        Assert.Null(problem);
        var (_, parsed) = RuleDocument.Parse(json!.Value, origin);
        Assert.True(parsed.IsValid, string.Join(" | ", parsed.Diagnostics));
        return Assert.IsType<T>(parsed.Rule);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string JobJson(params (string Id, bool Must)[] requirements) => JsonSerializer.Serialize(new
    {
        company = "Initech",
        title = "Platform Engineer",
        requirements = requirements.Select(r => new { id = r.Id, text = "text " + r.Id, kind = r.Must ? "must" : "nice" }),
    });

    private static string AssessmentJson(params (string Id, string Match)[] matches) => JsonSerializer.Serialize(new
    {
        matches = matches.Select(m => new { requirementId = m.Id, match = m.Match, evidence = m.Match == "missing" ? Array.Empty<string>() : ["acme-a1"] }),
        dealBreakersHit = Array.Empty<object>(),
    });

    public static TheoryData<string, string, string> FitExamples => new()
    {
        // §4.79 example A: musts r1 met, r2 partial, r3 missing; nices r4 met, r5 missing → 50, weak.
        {
            "A",
            JobJson(("r1", true), ("r2", true), ("r3", true), ("r4", false), ("r5", false)),
            AssessmentJson(("r1", "met"), ("r2", "partial"), ("r3", "missing"), ("r4", "met"), ("r5", "missing"))
        },

        // §4.79 example B: musts r1, r2 met; nices r3 met, r4 partial → 93.75 rounded to 94, strong.
        {
            "B",
            JobJson(("r1", true), ("r2", true), ("r3", false), ("r4", false)),
            AssessmentJson(("r1", "met"), ("r2", "met"), ("r3", "met"), ("r4", "partial"))
        },

        // Example B with two deal breakers hit: they are copied in order.
        {
            "B-dealbreakers",
            JobJson(("r1", true), ("r2", true), ("r3", false), ("r4", false)),
            AssessmentJson(("r1", "met"), ("r2", "met"), ("r3", "met"), ("r4", "partial"))
                .Replace("\"dealBreakersHit\":[]", "\"dealBreakersHit\":[{\"rule\":\"no-relocation\",\"reason\":\"on-site in Berlin\"},{\"rule\":\"salary\",\"reason\":\"below 90k\"}]", StringComparison.Ordinal)
        },
    };

    /// <summary>The careers pack's shipped <c>fit-score</c> rule, loaded as the registry loads it.</summary>
    private static readonly Lazy<ComputeRule> ShippedFitScore = new(() =>
    {
        var registration = new PackRegistration(CareersPack.PackId);
        new CareersPack().Register(registration);
        return Assert.IsType<ComputeRule>(PackRuleSet.Load(registration.Rules).Find("fit-score"));
    });

    [Theory]
    [MemberData(nameof(FitExamples))]
    public void FR515_the_fit_score_computation_writes_the_same_bytes_as_the_careers_handler(string example, string job, string assessment)
    {
        // 1.0.0 M96 (FR-518): the rule the careers pack ships (Rules/fit-score.rule.yaml), against the 0.9.0 handler's
        // function, byte for byte (M98: that function is the test oracle FitScoreOracle090 now).
        var expected = FitScoreOracle090.Fit(Job.Read(job), FitAssessment.Read(assessment));

        var result = ComputeRuleEvaluator.Evaluate(ShippedFitScore.Value, Json($$"""{ "job": {{job}}, "assessment": {{assessment}} }"""), null, null, Ct);

        Assert.True(result.State == ComputeState.Completed, $"example {example}: {result.Message}");
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(expected), System.Text.Encoding.UTF8.GetBytes(result.Output!));
    }

    [Fact]
    public void FR515_output_keys_are_written_in_declared_order_not_sorted()
    {
        var rule = Parse<ComputeRule>("key: order\ntype: compute\nlet:\n  b: '2'\n  a: 'b + 1'\noutput:\n  format: compact\n  value:\n    zeta: a\n    alpha: b\n");

        Assert.Equal("""{"zeta":3,"alpha":2}""", ComputeRuleEvaluator.Evaluate(rule, Json("{}"), null, null, Ct).Output);
    }

    [Fact]
    public void FR515_fail_when_fails_with_its_message_and_wait_when_waits_with_no_output_or_outcomes()
    {
        var rule = Parse<ComputeRule>("""
            key: settle
            type: compute
            inputs:
              market: { artifact: market }
            fail_when: { when: 'market.price < 0', message: "price {market.price} is negative" }
            wait_when: 'market.closed != true'
            output:
              value:
                price: market.price
            outcomes:
              - { metric: brier, value: 'market.price * market.price' }
            """);

        var failed = ComputeRuleEvaluator.Evaluate(rule, Json("""{ "market": { "price": -1, "closed": true } }"""), null, null, Ct);
        var waiting = ComputeRuleEvaluator.Evaluate(rule, Json("""{ "market": { "price": 0.5, "closed": false } }"""), null, null, Ct);
        var done = ComputeRuleEvaluator.Evaluate(rule, Json("""{ "market": { "price": 0.5, "closed": true } }"""), null, null, Ct);

        Assert.Equal((ComputeState.Failed, "price -1 is negative"), (failed.State, failed.Message));
        Assert.Equal((ComputeState.Waiting, null, 0), (waiting.State, waiting.Output, waiting.Outcomes.Count));
        Assert.Equal(ComputeState.Completed, done.State);
        Assert.Equal(("brier", 0.25m), (Assert.Single(done.Outcomes).Metric, done.Outcomes[0].Value));
    }

    [Fact]
    public void FR515_an_outcome_whose_metric_already_has_a_score_is_recorded_once()
    {
        var rule = Parse<ComputeRule>("key: once\ntype: compute\noutcomes:\n  - { metric: brier, value: '0.1' }\n  - { metric: log, value: '0.2' }\n");

        var result = ComputeRuleEvaluator.Evaluate(rule, Json("{}"), null, ["brier"], Ct);

        Assert.Equal(["log"], result.Outcomes.Select(o => o.Metric));
    }

    [Fact]
    public void FR515_a_formula_error_fails_with_its_code_and_the_rule_key()
    {
        var rule = Parse<ComputeRule>("key: broken\ntype: compute\noutput:\n  value:\n    x: 'sqrt(-1)'\n");

        var result = ComputeRuleEvaluator.Evaluate(rule, Json("{}"), null, null, Ct);

        Assert.Equal(ComputeState.Failed, result.State);
        Assert.Equal("FORMULA_EVAL", result.Error?.Code);
        Assert.StartsWith("broken: ", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR515_D_1_0_0_56_let_and_output_value_are_stored_as_ordered_lists_and_exported_as_mappings_in_order()
    {
        var (json, _) = PackYaml.Read("key: order\ntype: compute\nlet:\n  z: '1'\n  a: 'z + 1'\noutput:\n  value:\n    zeta: a\n    alpha: { inner: z }\n");
        var stored = RuleDefinitionForm.Normalise(UserPackRuleType.Compute, json!.Value.GetRawText());

        using (var document = JsonDocument.Parse(stored))
        {
            var lets = document.RootElement.GetProperty("let");
            Assert.Equal(JsonValueKind.Array, lets.ValueKind);
            Assert.Equal(["z", "a"], lets.EnumerateArray().Select(e => e.GetProperty("name").GetString()));
            Assert.Equal(JsonValueKind.Array, document.RootElement.GetProperty("output").GetProperty("value").ValueKind);
        }

        // The stored form parses to the same rule and output; the file writes mappings in the declared order.
        var parsed = RuleParser.Parse("order", UserPackRuleType.Compute, stored);
        Assert.True(parsed.IsValid, string.Join(" | ", parsed.Diagnostics));
        var file = RuleFiles.Write(new UserPackRule("order", UserPackRuleType.Compute, "Order", stored, "[]"));
        Assert.True(file.IndexOf("  z: ", StringComparison.Ordinal) < file.IndexOf("  a: ", StringComparison.Ordinal), file);
        Assert.True(file.IndexOf("zeta:", StringComparison.Ordinal) < file.IndexOf("alpha:", StringComparison.Ordinal), file);
        Assert.Equal(stored, RuleDefinitionForm.Normalise(UserPackRuleType.Compute, RuleDefinitionForm.Export(UserPackRuleType.Compute, stored)));
    }

    // ---- compute: and fetch: in a definition ----

    private const string Pipeline = """
        pipeline: fixture-compute
        version: 1
        title: Fixture compute
        trigger: { kind: manual }
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [score]

        artifacts:
          job_posting:    { title: Job, format: json, approval: auto_lock, cascade: none, input: true }
          fit_assessment: { title: Assessment, format: json, approval: auto_lock, cascade: none, input: true }
          fit:            { title: Fit, format: json, approval: auto_lock, cascade: downstream }

        statuses:
          scoring: { generic: active }

        stages:
          - id: score
            title: Score
            status: scoring
            compute: fit-score
            inputs: [job_posting, fit_assessment]
            output: fit
        """;

    private static PackCatalog CatalogOf(params RuleDefinition[] rules) =>
        new() { Rules = rules.ToDictionary(r => r.Key, r => r, StringComparer.Ordinal) };

    [Fact]
    public void FR515_compute_is_read_into_the_handler_slot_and_hashes_as_compute_with_no_handler_key()
    {
        var loaded = PipelineDefinitionLoader.ParseAndValidate(Pipeline, CatalogOf(Parse<ComputeRule>(FitScoreYaml)));

        Assert.Empty(loaded.Errors);
        Assert.Equal("compute:fit-score", loaded.Definition!.Stages[0].Handler);
        var canonical = DefinitionHash.CanonicalJson(loaded.Definition);
        Assert.Contains("\"compute\":\"fit-score\"", canonical, StringComparison.Ordinal);
        Assert.DoesNotContain("\"handler\"", canonical, StringComparison.Ordinal);
        var reread = PipelineDefinitionLoader.Parse(canonical);
        Assert.Equal(DefinitionHash.Compute(loaded.Definition), DefinitionHash.Compute(reread.Definition!));
    }

    [Fact]
    public void FR515_a_missing_rule_a_rule_of_the_other_type_and_an_unsupplyable_input_are_refused()
    {
        var fetch = ComputeFetchFixtures.Fetch("fit-score");
        var wrongType = PipelineDefinitionLoader.ParseAndValidate(Pipeline, CatalogOf(fetch)).Errors;
        var missing = PipelineDefinitionLoader.ParseAndValidate(Pipeline, CatalogOf()).Errors;
        var unsupplied = PipelineDefinitionLoader.ParseAndValidate(
            Pipeline.Replace("fit_assessment: { title", "fit_assessment_x: { title", StringComparison.Ordinal).Replace("[job_posting, fit_assessment]", "[job_posting]", StringComparison.Ordinal),
            CatalogOf(Parse<ComputeRule>(FitScoreYaml))).Errors;

        Assert.Contains(wrongType, e => e.Code == DefinitionErrorCodes.RuleInput && e.Path == "stages[0].compute");
        Assert.Contains(missing, e => e.Path == "stages[0].compute");
        Assert.Contains(unsupplied, e => e.Code == DefinitionErrorCodes.RuleInput && e.Path == "stages[0].compute.inputs.assessment");
    }

    [Fact]
    public void FR515_naming_both_a_handler_and_compute_or_writing_handler_compute_is_refused()
    {
        var both = PipelineDefinitionLoader.Parse(Pipeline.Replace("compute: fit-score", "compute: fit-score\n    handler: x.y", StringComparison.Ordinal)).Errors;
        var prefixed = PipelineDefinitionLoader.Parse(Pipeline.Replace("compute: fit-score", "handler: compute:fit-score", StringComparison.Ordinal)).Errors;

        Assert.NotEmpty(both);
        Assert.Contains(prefixed, e => e.Path == "stages[0].handler");
    }

    [Fact]
    public void FR515_wait_when_outside_a_follow_up_is_DEF_RULE_INPUT()
    {
        var waits = Parse<ComputeRule>(FitScoreYaml.Replace("output:\n", "wait_when: 'false'\noutput:\n", StringComparison.Ordinal));

        var errors = PipelineDefinitionLoader.ParseAndValidate(Pipeline, CatalogOf(waits)).Errors;

        Assert.Contains(errors, e => e.Code == DefinitionErrorCodes.RuleInput && e.Message.Contains("wait_when", StringComparison.Ordinal));
    }

    [Fact]
    public void FR515_a_user_pack_definition_may_name_its_own_compute_rule()
    {
        var definition = PipelineDefinitionLoader.Parse(Pipeline).Definition!;

        var errors = UserPackDefinitionRules.Validate(definition, new UserPackScope { PipelineId = "fixture-compute" });

        Assert.DoesNotContain(errors, e => e.Path.Contains("compute", StringComparison.Ordinal) || e.Code == DefinitionErrorCodes.UserPackCode);
    }

    [Fact]
    public void FR515_an_undeclared_outcome_metric_is_DEF_RULE_INPUT_and_a_repeated_one_is_refused_at_save()
    {
        var rule = Parse<ComputeRule>(FitScoreYaml.Replace("output:\n", "outcomes:\n  - { metric: fit, value: score }\noutput:\n", StringComparison.Ordinal));
        var declared = Pipeline + "\noutcomes:\n  - { metric: fit, title: Fit, kind: number, target: { stage: score } }\n";
        var (json, _) = PackYaml.Read(FitScoreYaml.Replace("output:\n", "outcomes:\n  - { metric: fit, value: score }\n  - { metric: fit, value: score }\noutput:\n", StringComparison.Ordinal));

        var undeclared = PipelineDefinitionLoader.ParseAndValidate(Pipeline, CatalogOf(rule)).Errors;
        var ok = PipelineDefinitionLoader.ParseAndValidate(declared, CatalogOf(rule)).Errors;
        var repeated = RuleDocument.Parse(json!.Value).Parsed;

        Assert.Contains(undeclared, e => e.Code == DefinitionErrorCodes.RuleInput && e.Message.Contains("doesn't declare", StringComparison.Ordinal));
        Assert.DoesNotContain(ok, e => e.Code == DefinitionErrorCodes.RuleInput);
        Assert.Contains(repeated.Diagnostics, d => d.Path == "outcomes[1].metric");
    }

    [Fact]
    public void FR515_4_120_two_stages_may_name_the_same_rule()
    {
        var two = Pipeline + "\n  - id: rescore\n    title: Rescore\n    status: scoring\n    compute: fit-score\n    inputs: [job_posting, fit_assessment]\n    output: fit\n";

        var loaded = PipelineDefinitionLoader.ParseAndValidate(two, CatalogOf(Parse<ComputeRule>(FitScoreYaml)));

        Assert.DoesNotContain(loaded.Errors, e => e.Code == DefinitionErrorCodes.DuplicateId);
    }
}
