using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Rules.RuleTestHelpers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>FR-512, FR-513, FR-521 (1.0.0 M94): a rule never throws on what it reads and never grows without bound: unreadable
/// inputs and digit runs, the findings and message caps, the official packs' examples run at load, the limits, and the
/// rules a stored definition names checked before it runs.</summary>
public sealed class RuleBoundsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void FR521_an_input_number_out_of_range_is_a_FORMULA_EVAL_finding_not_an_exception()
    {
        var rule = Rule(Checks("  - { id: R1, kind: require, that: 'doc.p < 1', message: m }\n"));

        var result = CheckRuleEvaluator.Evaluate(rule, Object("""{ "doc": { "p": 1e40 } }"""), Ct);

        Assert.Equal(FormulaErrorCodes.Eval, result.Error!.Code);
        var finding = Assert.Single(result.Findings);
        Assert.StartsWith("probe: FORMULA_EVAL: inputs.doc:", finding, StringComparison.Ordinal);
    }

    [Fact]
    public void FR521_a_31_digit_run_in_a_claim_is_skipped_not_an_overflow()
    {
        const string Check = "  - { id: G1, kind: numbers_grounded, over: doc.lines, as: l, text: l.text, sources: '[12]', message: \"{value}\" }\n";
        var rule = Rule(Checks(Check));

        var result = Run(rule, ("doc", """{ "lines": [{ "text": "Code 1234567890123456789012345678901 grew 12% and 7" }] }"""));

        Assert.Null(result.Error);
        Assert.Equal(["G1: 7"], result.Findings);
        Assert.Empty(FormulaText.Numbers("1234567890123456789012345678901"));
    }

    [Fact]
    public void FR521_more_than_500_findings_stop_with_FORMULA_LIMIT_keeping_the_first_500()
    {
        var rule = Rule(Checks("  - { id: E1, kind: each, over: 'range(1000)', as: i, that: 'false', message: \"{i}\" }\n"));

        var result = Run(rule);

        Assert.True(result.LimitHit);
        Assert.Equal(CheckRuleEvaluator.MaxFindings + 1, result.Findings.Count);
        Assert.Equal("E1: 499", result.Findings[CheckRuleEvaluator.MaxFindings - 1]);
        Assert.StartsWith("probe: FORMULA_LIMIT", result.Findings[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void FR521_banned_phrases_findings_are_capped_too()
    {
        var lines = string.Join(", ", Enumerable.Repeat("\"hype\"", 600));
        var rule = Rule(Checks("  - { id: B1, kind: banned_phrases, texts: doc.lines, phrases: '[\"hype\"]', message: \"{path}\" }\n"));

        var result = Run(rule, ("doc", $$"""{ "lines": [{{lines}}] }"""));

        Assert.True(result.LimitHit);
        Assert.Equal(CheckRuleEvaluator.MaxFindings + 1, result.Findings.Count);
    }

    [Fact]
    public void FR521_a_message_longer_than_1000_characters_is_cut_with_an_ellipsis()
    {
        var rule = Rule(Checks("  - { kind: require, that: 'false', message: \"long: {doc.t}\" }\n"));

        var finding = Assert.Single(Findings(rule, ("doc", $$"""{ "t": "{{new string('x', 5_000)}}" }""")));

        Assert.Equal(CheckRuleEvaluator.MaxMessageLength, finding.Length);
        Assert.EndsWith("x…", finding, StringComparison.Ordinal);
        Assert.StartsWith("long: x", finding, StringComparison.Ordinal);
    }

    [Fact]
    public void FR512_a_rule_holds_at_most_20_checks()
    {
        var checks = string.Concat(Enumerable.Repeat("  - { kind: require, that: 'true', message: m }\n", 21));

        var problem = Assert.Single(Problems(Checks(checks)));

        Assert.Equal((DefinitionErrorCodes.Parse, "checks"), (problem.Code, problem.Path));
        Assert.Equal(Domain.Packs.PackLimits.MaxRuleChecks, RuleParser.MaxChecks);
    }

    [Fact]
    public void FR512_references_with_where_but_no_over_is_DEF_PARSE()
    {
        var problem = Assert.Single(Problems(Checks("  - { kind: references, where: 'true', ids: doc.ids, in: notes, message: m }\n")));

        Assert.Equal((DefinitionErrorCodes.Parse, "checks[0].where"), (problem.Code, problem.Path));
    }

    private const string FailingExample = """
        key: strict
        type: check
        inputs:
          doc: output
        checks:
          - { id: R1, kind: require, that: doc.ok, message: "not ok" }
        examples:
          - { name: passes, inputs: { doc: { ok: false } }, findings: [] }
        """;

    [Fact]
    public void FR513_a_pack_rule_whose_example_fails_is_invalid_and_fails_the_registry()
    {
        var set = PackRuleSet.Load([new PackDefinitionSource("x", "strict.rule.yaml", FailingExample)]);

        Assert.Empty(set.Rules);
        Assert.Contains(RuleErrorCodes.ExampleFailed, set.Invalid["strict"], StringComparison.Ordinal);
        Assert.Equal(("strict.rule.yaml", RuleErrorCodes.ExampleFailed), (set.FileErrors[0].File, set.FileErrors[0].Error.Code));

        var registry = new PipelineRegistry([new FixtureRulesPack(), new OneRulePack(FailingExample)], [], []);
        Assert.False(registry.IsValid);
        var (source, error) = Assert.Single(registry.Errors);
        Assert.Equal(("one-rule", "strict.rule.yaml", RuleErrorCodes.ExampleFailed), (source.PackId, source.Name, error.Code));
    }

    [Fact]
    public void FR513_a_pack_rule_whose_examples_pass_loads()
    {
        var set = PackRuleSet.Load([new PackDefinitionSource("x", "strict.rule.yaml", FailingExample.Replace("findings: []", "findings: [\"R1: not ok\"]", StringComparison.Ordinal))]);

        Assert.IsType<CheckRule>(set.Find("strict"));
        Assert.Empty(set.FileErrors);
    }

    [Fact]
    public void FR513_a_stored_definition_naming_a_rule_its_pack_cannot_run_is_not_runnable()
    {
        var registry = FixtureRulesPack.Registry();
        var definition = Fixtures.Load(FixtureRulesPack.DefinitionName);
        var rules = new Dictionary<string, RuleDefinition>(registry.RulesOf(FixtureRulesPack.PipelineId).Rules, StringComparer.Ordinal);
        rules.Remove("spread");
        rules["no-hype"] = rules["citations"]; // reads 'notes', still declared: runnable

        Assert.Equal(["spread"], RuleReferences.Unrunnable(definition, rules));
        Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, definition, FixtureRulesPack.PipelineId));
        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, definition, FixtureRulesPack.PipelineId));
        Assert.Contains("rule:settled", PipelineDefinitionResolver.MissingNames(registry, definition, "other-pack"));
        Assert.False(PipelineDefinitionResolver.IsRunnable(registry, definition, "other-pack"));
    }

    [Fact]
    public void FR513_a_stored_definition_whose_rule_reads_output_on_requires_is_not_runnable()
    {
        var definition = Fixtures.Load(FixtureRulesPack.DefinitionName);
        var rules = new Dictionary<string, RuleDefinition>(FixtureRulesPack.Registry().RulesOf(FixtureRulesPack.PipelineId).Rules, StringComparer.Ordinal);
        rules["notes-ready"] = rules["citations"]; // the requires rule now reads 'output'

        Assert.Equal(["notes-ready"], RuleReferences.Unrunnable(definition, rules));
    }

    [Fact]
    public void FR513_a_rule_error_finding_is_not_prefixed_twice()
    {
        var check = new BoundCheck("no-hype", new CheckRuleGuard(Rule(Checks("  - { kind: require, that: 'true', message: m }\n")), "x"), null);
        var guard = new BoundCheck("some.guard", new CheckRuleGuardStub(), null);

        Assert.Equal("no-hype: FORMULA_EVAL: x", check.Attribute("no-hype: FORMULA_EVAL: x"));
        Assert.Equal("no-hype: V1: line [0]", check.Attribute("V1: line [0]"));
        Assert.Equal("some.guard: some.guard: FORMULA_EVAL: x", guard.Attribute("some.guard: FORMULA_EVAL: x"));
    }

    private sealed class CheckRuleGuardStub : IGuard
    {
        public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken) => Task.FromResult(GuardResult.Pass);
    }

    private sealed class OneRulePack(string yaml) : IPipelinePack
    {
        public string Id => "one-rule";

        public void Register(IPackRegistry registry) => registry.AddRule("strict.rule.yaml", yaml);
    }
}
