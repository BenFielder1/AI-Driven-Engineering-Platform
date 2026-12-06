using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>Reads and runs check rules for the FR-512–FR-514 and FR-521 tests.</summary>
internal static class RuleTestHelpers
{
    /// <summary>§4.119's example rule, verbatim.</summary>
    public const string CitationsYaml = """
        key: citations
        type: check
        inputs:
          script: output
          notes: { artifact: research_notes }
        checks:
          - id: S1
            kind: each
            over: script.lines
            as: l
            where: l.kind == "claim"
            that: size(l.factIds) > 0
            message: "{path} is a claim with no fact"
          - id: S2
            kind: references
            over: script.lines
            as: l
            ids: l.factIds
            in: notes.facts.map(f, f.id)
            message: "{path} cites {id}, which isn't in the research notes"
          - id: S3
            kind: numbers_grounded
            over: script.lines
            as: l
            where: l.kind == "claim"
            text: l.text
            sources: notes.facts.filter(f, f.id in l.factIds).map(f, f.claim)
            skip_windows: true
            message: "{path} states {value}, which its facts don't support"
        """;

    /// <summary>The notes of §4.119's example: <c>f1</c> ("Revenue grew 12% in 2025") and <c>f2</c>.</summary>
    public const string Notes = """{ "facts": [{ "id": "f1", "claim": "Revenue grew 12% in 2025" }, { "id": "f2", "claim": "Costs fell by a third" }] }""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A rule file (YAML) parsed; fails the test with its diagnostics when it doesn't parse.</summary>
    public static CheckRule Rule(string yaml)
    {
        var (json, problem) = PackYaml.Read(yaml);
        Assert.Null(problem);
        var (document, parsed) = RuleDocument.Parse(json!.Value);
        Assert.True(parsed.IsValid, string.Join(" | ", parsed.Diagnostics));
        Assert.NotNull(document);
        return Assert.IsType<CheckRule>(parsed.Rule);
    }

    /// <summary>The diagnostics of a rule file that doesn't parse.</summary>
    public static IReadOnlyList<RuleDiagnostic> Problems(string yaml)
    {
        var (json, problem) = PackYaml.Read(yaml);
        Assert.Null(problem);
        var (_, parsed) = RuleDocument.Parse(json!.Value);
        Assert.False(parsed.IsValid);
        return parsed.Diagnostics;
    }

    /// <summary>A check rule of <paramref name="checksYaml"/> (indented list items) with inputs <c>doc: output</c> and
    /// <c>notes: { artifact: notes }</c>.</summary>
    public static string Checks(string checksYaml) =>
        "key: probe\ntype: check\ninputs:\n  doc: output\n  notes: { artifact: notes }\nchecks:\n" + checksYaml;

    /// <summary>Evaluates <paramref name="rule"/> on JSON input values.</summary>
    public static CheckRuleResult Run(CheckRule rule, params (string Name, string Json)[] inputs) =>
        CheckRuleEvaluator.Evaluate(rule, inputs.ToDictionary(i => i.Name, i => FormulaValue.FromJson(i.Json), StringComparer.Ordinal), Ct);

    /// <summary>The findings of <paramref name="rule"/> on JSON input values.</summary>
    public static IReadOnlyList<string> Findings(CheckRule rule, params (string Name, string Json)[] inputs) => Run(rule, inputs).Findings;

    /// <summary>A JSON object of input values.</summary>
    public static JsonElement Object(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>A user pack rule of <paramref name="yaml"/> (its definition JSON split from the file).</summary>
    public static UserPackRule PackRule(string yaml)
    {
        var (json, _) = PackYaml.Read(yaml);
        var (document, parsed) = RuleDocument.Parse(json!.Value);
        Assert.True(parsed.IsValid, string.Join(" | ", parsed.Diagnostics));
        return new UserPackRule(document!.Key, document.Type, document.Title, document.Definition, document.Examples);
    }
}
