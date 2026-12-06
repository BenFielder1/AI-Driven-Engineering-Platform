using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Tests.Pipelines;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-513 (1.0.0 M94, §4.120): <c>{ rule: &lt;key&gt; }</c> in a definition: where it may be named, how it is read, hashed
/// and validated (<c>DEF_RULE_INPUT</c>), on the <c>fixture-rules</c> engine fixture.
/// </summary>
public sealed class RuleDefinitionTests
{
    private static readonly PipelineRegistry Registry = FixtureRulesPack.Registry();

    private static PackCatalog Catalog
    {
        get
        {
            var rules = Registry.RulesOf(FixtureRulesPack.PipelineId);
            return new PackCatalog { Rules = rules.Rules, InvalidRules = rules.Invalid, JobTypes = FixtureRulesPack.JobTypes };
        }
    }

    private static string Fixture => Fixtures.Read(FixtureRulesPack.DefinitionName);

    private static IReadOnlyList<DefinitionError> Errors(string yaml, PackCatalog? catalog = null) =>
        PipelineDefinitionLoader.ParseAndValidate(yaml, catalog ?? Catalog).Errors;

    private static string Edit(string from, string to)
    {
        Assert.Contains(from, Fixture, StringComparison.Ordinal);
        return Fixture.Replace(from, to, StringComparison.Ordinal);
    }

    [Fact]
    public void FR513_the_fixture_with_its_five_rules_registers_valid()
    {
        Assert.True(Registry.IsValid, string.Join(" | ", Registry.Errors.Select(e => e.Error.ToString())));
        Assert.Equal(FixtureRulesPack.RuleKeys.Order(StringComparer.Ordinal), Registry.RulesOf(FixtureRulesPack.PipelineId).Rules.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(Registry.RulesOf(FixtureRulesPack.PipelineId).Invalid);
    }

    [Fact]
    public void FR513_a_rule_is_read_wherever_a_guard_is_allowed()
    {
        var definition = Fixtures.Load(FixtureRulesPack.DefinitionName);
        var (script, aggregate, debate) = (definition.Stages[0], definition.Stages[2], definition.Stages[3]);

        Assert.Equal("notes-ready", Assert.IsType<RuleRequirement>(script.Requires[1]).Rule);
        Assert.Equal(("citations", null, null), (script.Validate[0].Rule, script.Validate[0].Guard, script.Validate[0].Agent));
        Assert.Equal("no-hype", script.Veto[0].Rule);
        Assert.Equal(("spread", null), (aggregate.Aggregate!.DisagreementRule, aggregate.Aggregate.DisagreementGuard));
        Assert.Equal("settled", debate.Conversation!.Stop!.Rule);
        Assert.True(debate.Conversation.Stop.HasCheck);
        Assert.Equal(
            [("notes-ready", InputPlace.Requires), ("citations", InputPlace.Validate), ("no-hype", InputPlace.Veto)],
            RuleReferences.Of(script, "stages[0]").Select(r => (r.Rule, r.Place)));
    }

    [Fact]
    public void FR513_a_rule_entry_hashes_as_rule_and_reads_back_to_the_same_hash()
    {
        var definition = Fixtures.Load(FixtureRulesPack.DefinitionName);
        var canonical = DefinitionHash.CanonicalJson(definition);

        Assert.Contains("""{"rule":"citations"}""", canonical, StringComparison.Ordinal);
        Assert.Contains("""{"rule":"notes-ready"}""", canonical, StringComparison.Ordinal);
        Assert.Contains("""{"rule":"spread"}""", canonical, StringComparison.Ordinal);
        Assert.Contains("""{"rule":"settled"}""", canonical, StringComparison.Ordinal);
        var reread = PipelineDefinitionLoader.Parse(canonical);
        Assert.Empty(reread.Errors);
        Assert.Equal(DefinitionHash.Compute(definition), DefinitionHash.Compute(reread.Definition!));
    }

    [Fact]
    public void FR513_a_definition_naming_no_rule_hashes_as_before()
    {
        // The pinned fixture hash (as DeclaredInputsHashTests pins the official ones): no 'rule' key is written.
        var canonical = DefinitionHash.CanonicalJson(Fixtures.Load("fixture-review.pipeline.yaml"));

        Assert.DoesNotContain("\"rule\"", canonical, StringComparison.Ordinal);
        Assert.Equal(AgentBindingHashTests.FixtureReviewHash, DefinitionHash.Compute(Fixtures.Load("fixture-review.pipeline.yaml")));
    }

    [Fact]
    public void FR513_naming_a_rule_the_pack_does_not_have_is_DEF_RULE_INPUT_and_in_a_user_pack_DEF_USER_PACK_REFERENCE()
    {
        var yaml = Edit("- { rule: citations }", "- { rule: missing }");

        var error = Assert.Single(Errors(yaml));
        Assert.Equal((DefinitionErrorCodes.RuleInput, "stages[0].validate[0].rule"), (error.Code, error.Path));
        Assert.Contains("'missing'", error.Message, StringComparison.Ordinal);
        Assert.Equal(DefinitionErrorCodes.UserPackReference, Assert.Single(Errors(yaml, Catalog with { UnknownRuleCode = DefinitionErrorCodes.UserPackReference })).Code);
    }

    [Fact]
    public void FR513_naming_a_rule_of_the_wrong_type_is_DEF_RULE_INPUT()
    {
        var rules = new Dictionary<string, RuleDefinition>(Catalog.Rules, StringComparer.Ordinal) { ["citations"] = new ComputeStub("citations") };

        var error = Assert.Single(Errors(Fixture, Catalog with { Rules = rules }));

        Assert.Equal((DefinitionErrorCodes.RuleInput, "stages[0].validate[0].rule"), (error.Code, error.Path));
        Assert.Contains("only a 'check' rule", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR513_a_rule_that_does_not_parse_is_DEF_RULE_INPUT_naming_its_problem()
    {
        var catalog = Catalog with { InvalidRules = new Dictionary<string, string>(StringComparer.Ordinal) { ["no-hype"] = "FORMULA_SYNTAX at checks[0].texts" } };
        var rules = new Dictionary<string, RuleDefinition>(catalog.Rules, StringComparer.Ordinal);
        rules.Remove("no-hype");

        var error = Assert.Single(Errors(Fixture, catalog with { Rules = rules }));

        Assert.Equal((DefinitionErrorCodes.RuleInput, "stages[0].veto[0].rule"), (error.Code, error.Path));
        Assert.Contains("FORMULA_SYNTAX", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR513_a_requires_rule_reading_output_is_DEF_RULE_INPUT()
    {
        // citations reads 'output', which a requires check runs before.
        var errors = Errors(Edit("- { rule: notes-ready }", "- { rule: citations }"));

        var error = Assert.Single(errors);
        Assert.Equal((DefinitionErrorCodes.RuleInput, "stages[0].requires[1].rule.inputs.script"), (error.Code, error.Path));
    }

    [Fact]
    public void FR513_a_rule_reading_aggregate_outside_an_aggregating_stage_is_DEF_RULE_INPUT()
    {
        var error = Assert.Single(Errors(Edit("- { rule: no-hype }", "- { rule: spread }")));

        Assert.Equal((DefinitionErrorCodes.RuleInput, "stages[0].veto[0].rule.inputs.branches"), (error.Code, error.Path));
        Assert.Contains("doesn't aggregate", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR513_a_rule_reading_an_artifact_the_definition_does_not_declare_is_DEF_RULE_INPUT()
    {
        var yaml = Edit("  research_notes: { title: Research notes, format: json, approval: auto_lock, cascade: none, input: true }\n", string.Empty)
            .Replace("inputs: [research_notes]", "inputs: []", StringComparison.Ordinal)
            .Replace("      - { input: research_notes }\n", string.Empty, StringComparison.Ordinal);

        var errors = Errors(yaml);

        Assert.Contains(errors, e => e is { Code: DefinitionErrorCodes.RuleInput, Path: "stages[0].requires[0].rule.inputs.notes" });
        Assert.Contains(errors, e => e is { Code: DefinitionErrorCodes.RuleInput, Path: "stages[0].validate[0].rule.inputs.notes" });
        Assert.All(errors, e => Assert.Equal(DefinitionErrorCodes.RuleInput, e.Code));
    }

    [Fact]
    public void FR513_inputs_beside_a_rule_is_DEF_PARSE_because_a_rule_declares_its_own()
    {
        var parsed = PipelineDefinitionLoader.Parse(Edit("- { rule: citations }", "- { rule: citations, inputs: { script: output } }"));

        var error = Assert.Single(parsed.Errors);
        Assert.Equal((DefinitionErrorCodes.Parse, "stages[0].validate[0].inputs"), (error.Code, error.Path));
    }

    [Fact]
    public void FR513_a_veto_naming_a_guard_and_a_rule_is_DEF_PARSE()
    {
        var errors = Errors(Edit("- { rule: no-hype }", "- { rule: no-hype, guard: fixture.other }"));

        Assert.Contains(errors, e => e is { Code: DefinitionErrorCodes.Parse, Path: "stages[0].veto[0]" });
    }

    [Fact]
    public void FR513_a_validate_entry_naming_an_agent_and_a_rule_is_DEF_PARSE()
    {
        var yaml = Edit("    validate:\n      - { rule: citations }", "    agents:\n      - { key: checker, job_type: stage.run }\n    validate:\n      - { rule: citations, agent: checker }");

        Assert.Contains(Errors(yaml), e => e is { Code: DefinitionErrorCodes.Parse, Path: "stages[0].validate[0]" });
    }

    [Fact]
    public void FR513_a_rule_in_loop_requires_is_DEF_RULE_INPUT()
    {
        var yaml = Edit("    veto:\n", "    loop: { to: script, max_iterations: 2, requires: [{ rule: notes-ready }] }\n    veto:\n");

        Assert.Contains(Errors(yaml), e => e is { Code: DefinitionErrorCodes.RuleInput, Path: "stages[0].loop.requires[0].rule" });
    }

    [Fact]
    public void FR513_a_stop_with_a_rule_and_a_phrase_is_DEF_PARSE()
    {
        var errors = Errors(Edit("stop: { rule: settled }", "stop: { rule: settled, phrase: done }"));

        Assert.Contains(errors, e => e is { Code: DefinitionErrorCodes.Parse, Path: "stages[3].conversation.stop" });
    }

    [Fact]
    public void FR513_a_rule_file_that_does_not_parse_is_listed_as_invalid_by_its_key()
    {
        var set = PackRuleSet.Load([new PackDefinitionSource("x", "bad.rule.yaml", "key: bad\ntype: check\nchecks:\n  - kind: require\n    that: 'eval(1)'\n    message: m\n")]);

        Assert.Empty(set.Rules);
        Assert.Contains("FORMULA_UNKNOWN_NAME", set.Invalid["bad"], StringComparison.Ordinal);
    }

    [Fact]
    public void FR513_the_canvas_keeps_a_definition_naming_rules_where_it_has_no_place_for_them_in_yaml_mode()
    {
        // M95 (D-1.0.0-57): rules in validate, veto and requires are on the canvas; an aggregate's disagreement rule, a
        // conversation's stop rule (flow constructs) and an { input } requirement aren't.
        var blockers = Domain.Packs.Canvas.CanvasExpressibility.Blockers(Fixtures.Load(FixtureRulesPack.DefinitionName));

        Assert.Contains("flow constructs", blockers);
        Assert.Contains("requires", blockers);
        Assert.DoesNotContain("rules", blockers);
    }

    private sealed record ComputeStub(string Key) : RuleDefinition(Key, UserPackRuleType.Compute);
}
