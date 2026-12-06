using System.Diagnostics.Metrics;
using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Rules;
using static Tevrin.Engine.Tests.Rules.RuleTestHelpers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>FR-512, FR-513, FR-521 (1.0.0 M94): run-time formula errors and limits as findings, the tester trace and
/// examples, a rule as a guard (requires, veto, disagreement verdicts), the user pack snapshot's rules, and the
/// per-pack counters.</summary>
public sealed class RuleEvaluationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void FR512_a_run_time_formula_error_is_a_finding_naming_the_rule_after_earlier_findings()
    {
        var rule = Rule(Checks("""
              - { id: A, kind: require, that: 'false', message: "first" }
              - { id: B, kind: require, that: 'doc.n / 0 > 1', message: "never" }
              - { id: C, kind: require, that: 'false', message: "not reached" }

            """));

        var result = Run(rule, ("doc", """{ "n": 1 }"""));

        Assert.Equal(2, result.Findings.Count);
        Assert.Equal("A: first", result.Findings[0]);
        Assert.StartsWith("probe: FORMULA_EVAL", result.Findings[1], StringComparison.Ordinal);
        Assert.Contains("checks[1].that", result.Findings[1], StringComparison.Ordinal);
        Assert.Equal(FormulaErrorCodes.Eval, result.Error!.Code);
        Assert.False(result.LimitHit);
    }

    [Fact]
    public void FR512_a_condition_that_is_not_a_boolean_is_FORMULA_EVAL()
    {
        var result = Run(Rule(Checks("  - { kind: require, that: doc.n, message: m }\n")), ("doc", """{ "n": 3 }"""));

        Assert.Equal(FormulaErrorCodes.Eval, result.Error!.Code);
    }

    [Fact]
    public void FR512_a_rule_exceeding_the_shared_step_budget_is_FORMULA_LIMIT()
    {
        var rule = Rule(Checks("  - { kind: each, over: 'range(10000)', as: i, that: 'size(range(10000).filter(x, x > i)) >= 0', message: m }\n"));

        var result = Run(rule);

        Assert.True(result.LimitHit);
        Assert.StartsWith("probe: FORMULA_LIMIT", Assert.Single(result.Findings), StringComparison.Ordinal);
    }

    [Fact]
    public void FR512_evaluation_is_cancellable()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var rule = Rule(Checks("  - { kind: each, over: 'range(10000)', as: i, that: 'i >= 0', message: m }\n"));

        Assert.ThrowsAny<OperationCanceledException>(() => CheckRuleEvaluator.Evaluate(rule, new Dictionary<string, FormulaValue>(StringComparer.Ordinal), cancelled.Token));
    }

    [Fact]
    public void FR512_the_tester_traces_each_formula_with_its_path_and_item()
    {
        var rule = Rule(Checks("  - { id: E1, kind: each, over: doc.items, as: i, that: 'i > 0', message: \"{path}\" }\n"));

        var result = RuleValidation.Test(rule, Object("""{ "doc": { "items": [1, -1] } }"""), Ct);

        Assert.Equal(["E1: items[1]"], result.Findings);
        Assert.Contains(result.Trace, t => t.Path == "checks[0].over" && t.Item is null);
        Assert.Contains(result.Trace, t => t.Path == "checks[0].that" && t.Item == "items[1]" && t.Value == FormulaValue.False);
        Assert.Empty(Run(rule, ("doc", """{ "items": [] }""")).Trace);
    }

    [Fact]
    public void FR512_examples_must_match_the_findings_or_the_rule_is_RULE_EXAMPLE_FAILED()
    {
        var rule = PackRule(CitationsYaml);
        var script = """{ "lines": [{ "kind": "claim", "text": "Revenue grew 15%", "factIds": ["f1"] }] }""";
        var examples = JsonSerializer.Serialize(new object[]
        {
            new { name = "grounded", inputs = new { script = JsonDocument.Parse("""{ "lines": [] }""").RootElement, notes = JsonDocument.Parse(Notes).RootElement }, findings = Array.Empty<string>() },
            new { name = "wrong", inputs = new { script = JsonDocument.Parse(script).RootElement, notes = JsonDocument.Parse(Notes).RootElement }, findings = Array.Empty<string>() },
        });

        var validated = RuleValidation.Validate(rule.Key, rule.Type, rule.Definition, examples, Ct);

        var problem = Assert.Single(validated.Diagnostics);
        Assert.Equal((RuleErrorCodes.ExampleFailed, "examples.wrong"), (problem.Code, problem.Path));
        Assert.Contains("S3: lines[0] states 15,", problem.Message, StringComparison.Ordinal);
        Assert.Equal(2, validated.Examples.Count);
    }

    [Fact]
    public async Task FR513_a_rule_as_a_guard_passes_when_it_finds_nothing_and_fails_with_its_findings()
    {
        var guard = new CheckRuleGuard(Rule(CitationsYaml), "fixture-rules");
        var bad = Object($$"""{ "script": { "lines": [{ "kind": "claim", "text": "x", "factIds": [] }] }, "notes": {{Notes}} }""");

        var passed = await guard.EvaluateAsync(Context(Object($$"""{ "script": { "lines": [] }, "notes": {{Notes}} }""")), Ct);
        var failed = await guard.EvaluateAsync(Context(bad), Ct);

        Assert.True(passed.Ok);
        Assert.False(failed.Ok);
        Assert.Equal(["S1: lines[0] is a claim with no fact"], failed.Reasons);
    }

    [Fact]
    public void FR513_a_requires_rule_with_findings_blocks_the_stage_with_them()
    {
        var definition = Pipelines.Fixtures.Load(FixtureRulesPack.DefinitionName);
        var requires = definition.Stages[0].Requires;
        RunFacts Facts(params string[] findings) => new()
        {
            PresentInputs = ["research_notes"],
            Guards = new Dictionary<string, GuardResult>(StringComparer.Ordinal) { [RuleReferences.FactKey("notes-ready")] = RuleReferences.Verdict(findings) },
        };

        Assert.Equal(["R1: the research notes have no facts"], PipelineStateMachine.UnmetRequirements(requires, Facts("R1: the research notes have no facts"), definition));
        Assert.Empty(PipelineStateMachine.UnmetRequirements(requires, Facts(), definition));
    }

    [Fact]
    public void FR513_a_user_pack_version_carries_its_snapshot_rules()
    {
        var set = PackRuleSet.From([PackRule(CitationsYaml)]);

        Assert.IsType<CheckRule>(set.Find("citations"));
        Assert.Null(set.Find("missing"));
        Assert.Empty(PackRuleSet.Empty.Rules);
    }

    [Fact]
    public void FR521_evaluations_findings_and_limit_hits_are_counted_per_pack_with_user_packs_as_user()
    {
        var counts = new Dictionary<(string, string), long>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == RuleTelemetry.MeterName)
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == RuleTelemetry.PackTag && tag.Value is "fr521-pack" or RuleTelemetry.UserPack)
                {
                    lock (counts)
                    {
                        var key = (instrument.Name, (string)tag.Value!);
                        counts[key] = counts.GetValueOrDefault(key) + value;
                    }
                }
            }
        });
        listener.Start();
        var limited = Run(Rule(Checks("  - { kind: each, over: 'range(10000)', as: i, that: 'size(range(10000).filter(x, x > i)) >= 0', message: m }\n")));
        var found = Run(Rule(Checks("  - { kind: require, that: 'false', message: a }\n  - { kind: require, that: 'false', message: b }\n")));

        RuleTelemetry.Record("fr521-pack", found);
        RuleTelemetry.Record("fr521-pack", limited);
        RuleTelemetry.Record(UserPackIds.ForContentHash("abc"), found);

        Assert.Equal(2, counts[(RuleTelemetry.EvaluationsName, "fr521-pack")]);
        Assert.Equal(3, counts[(RuleTelemetry.FindingsName, "fr521-pack")]);
        Assert.Equal(1, counts[(RuleTelemetry.LimitHitsName, "fr521-pack")]);
        Assert.True(counts[(RuleTelemetry.EvaluationsName, RuleTelemetry.UserPack)] >= 1);
        Assert.Equal(RuleTelemetry.UserPack, RuleTelemetry.PackOf(UserPackIds.ForContentHash("abc")));
    }

    private static GuardContext Context(JsonElement inputs) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), "script", Domain.Gates.ApprovalMode.Advisory, FactBag.Empty.With(new DeclaredInputsFact(inputs)));
}
