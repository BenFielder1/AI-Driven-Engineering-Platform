using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using static Tevrin.Engine.Tests.Rules.RuleTestHelpers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>FR-512, FR-513 (1.0.0 M94): a rule is checked as it is saved: its shape (<c>DEF_PARSE</c>), its inputs, and
/// every formula and message (<c>FORMULA_SYNTAX</c>, <c>FORMULA_UNKNOWN_NAME</c>) with the path and position.</summary>
public sealed class RuleParserTests
{
    private static RuleDiagnostic Problem(string checksYaml) => Assert.Single(Problems(Checks(checksYaml)));

    [Fact]
    public void FR512_an_unknown_kind_is_DEF_PARSE_listing_the_kinds()
    {
        var problem = Problem("  - { kind: contains, message: m }\n");

        Assert.Equal((DefinitionErrorCodes.Parse, "checks[0].kind"), (problem.Code, problem.Path));
        Assert.Contains("quote_in_source", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR512_a_check_needs_its_message_and_required_parameters()
    {
        Assert.Equal("checks[0].message", Problem("  - { kind: require, that: 'true' }\n").Path);
        Assert.Equal("checks[0].that", Problem("  - { kind: require, message: m }\n").Path);
        Assert.Equal("checks[0].unit", Problem("  - { kind: length, value: doc, message: m }\n").Path);
    }

    [Fact]
    public void FR512_a_parameter_of_another_kind_is_DEF_PARSE()
    {
        var problem = Problem("  - { kind: require, that: 'true', over: doc, message: m }\n");

        Assert.Equal((DefinitionErrorCodes.Parse, "checks[0].over"), (problem.Code, problem.Path));
    }

    [Fact]
    public void FR512_over_needs_as_and_as_may_not_hide_an_input()
    {
        Assert.Equal("checks[0].as", Problem("  - { kind: each, over: doc, that: 'true', message: m }\n").Path);
        Assert.Equal("checks[0].as", Problem("  - { kind: each, over: doc, as: notes, that: 'true', message: m }\n").Path);
    }

    [Fact]
    public void FR512_a_formula_syntax_error_has_its_path_and_position()
    {
        var problem = Problem("  - { kind: require, that: 'doc.a + * 2', message: m }\n");

        Assert.Equal((FormulaErrorCodes.Syntax, "checks[0].that", 8), (problem.Code, problem.Path, problem.Position));
    }

    [Fact]
    public void FR513_eval_is_FORMULA_UNKNOWN_NAME_when_the_rule_is_saved()
    {
        var problem = Problem("  - { kind: require, that: 'eval(doc)', message: m }\n");

        Assert.Equal((FormulaErrorCodes.UnknownName, "checks[0].that", 0), (problem.Code, problem.Path, problem.Position));
    }

    [Fact]
    public void FR512_a_name_that_is_not_an_input_or_the_item_is_FORMULA_UNKNOWN_NAME()
    {
        Assert.Equal(FormulaErrorCodes.UnknownName, Problem("  - { kind: require, that: 'size(script) > 0', message: m }\n").Code);

        // The item variable exists only in the per-item parameters, not in 'over' or 'when'.
        Assert.Equal("checks[0].over", Problem("  - { kind: each, over: 'i', as: i, that: 'true', message: m }\n").Path);
    }

    [Fact]
    public void FR512_a_message_value_must_be_a_name_the_check_has_with_its_position_in_the_message()
    {
        var problem = Problem("  - { kind: require, that: 'true', message: \"bad {value}\" }\n");

        Assert.Equal((FormulaErrorCodes.UnknownName, "checks[0].message", 5), (problem.Code, problem.Path, problem.Position));
        Assert.Equal(FormulaErrorCodes.Syntax, Problem("  - { kind: require, that: 'true', message: \"bad {path\" }\n").Code);
    }

    [Fact]
    public void FR512_check_ids_are_unique_and_short()
    {
        Assert.Equal("checks[1].id", Problem("  - { id: A1, kind: require, that: 'true', message: m }\n  - { id: A1, kind: require, that: 'true', message: m }\n").Path);
        Assert.Equal("checks[0].id", Problem("  - { id: '1A', kind: require, that: 'true', message: m }\n").Path);
    }

    [Fact]
    public void FR513_inputs_use_the_declared_input_shapes()
    {
        var rule = Rule("""
            key: shapes
            type: check
            inputs:
              out: output
              profile: { artifact: profile, version: pinned, optional: true }
              all: { artifact: profile, version: all }
              earlier: { from_runs: { pipeline: other, artifact: x, window: 30d, with_outcomes: true } }
              warnings: { validator_warnings: profile }
              clock: now
            checks:
              - { kind: require, that: 'out != null', message: m }
            """);

        Assert.Equal(
            [DeclaredInputKind.Output, DeclaredInputKind.Artifact, DeclaredInputKind.Artifact, DeclaredInputKind.FromRuns, DeclaredInputKind.ValidatorWarnings, DeclaredInputKind.Now],
            rule.Inputs!.Entries.Select(e => e.Kind));
        Assert.Equal((InputVersion.Pinned, true), (rule.Inputs.Entries[1].Version, rule.Inputs.Entries[1].Optional));
        Assert.True(rule.Inputs.Entries[3].FromRuns!.WithOutcomes);
    }

    [Fact]
    public void FR513_a_bad_input_is_DEF_PARSE()
    {
        var problems = Problems("key: my-rule\ntype: check\ninputs:\n  x: yesterday\n  Bad: now\n  y: { artifact: a, from_runs: { pipeline: p, artifact: a, window: 1d } }\nchecks:\n  - { kind: require, that: 'true', message: m }\n");

        Assert.Equal(["inputs.x", "inputs.Bad", "inputs.y"], problems.Select(p => p.Path));
        Assert.All(problems, p => Assert.Equal(DefinitionErrorCodes.Parse, p.Code));
    }

    [Fact]
    public void FR515_a_computation_with_neither_an_output_nor_an_outcome_is_refused_at_output()
    {
        var parsed = RuleParser.Parse("fit-score", UserPackRuleType.Compute, """{ "let": {} }""");

        Assert.False(parsed.IsValid);
        Assert.Equal("output", Assert.Single(parsed.Diagnostics).Path);
    }

    [Fact]
    public void FR513_a_definition_key_or_type_must_match_the_rule()
    {
        var parsed = RuleParser.Parse("a", UserPackRuleType.Check, """{ "key": "b", "type": "check", "checks": [{ "kind": "require", "that": "true", "message": "m" }] }""");

        Assert.Equal("key", Assert.Single(parsed.Diagnostics).Path);
    }

    [Fact]
    public void FR513_a_rule_file_needs_its_key_and_type()
    {
        Assert.Equal(["key", "type"], Problems("checks: []\n").Select(p => p.Path));
    }

    [Fact]
    public void FR513_a_rule_file_splits_into_key_type_title_definition_and_examples()
    {
        var rule = PackRule("key: my-rule\ntype: check\ntitle: My rule\nexamples: []\nchecks:\n  - { kind: require, that: 'true', message: m }\n");

        Assert.Equal(("my-rule", UserPackRuleType.Check, "My rule", "[]"), (rule.Key, rule.Type, rule.Title, rule.Examples));
        Assert.DoesNotContain("title", rule.Definition, StringComparison.Ordinal);
        Assert.DoesNotContain("examples", rule.Definition, StringComparison.Ordinal);
        Assert.True(RuleParser.Parse(rule.Key, rule.Type, rule.Definition).IsValid);
    }
}
