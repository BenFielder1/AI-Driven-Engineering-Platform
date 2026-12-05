using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>FR-514: a rule example: a name, sample input values (a JSON object by input name) and the findings it expects
/// (a check rule; empty: it expects none).</summary>
public sealed record RuleExample(string Name, JsonElement Inputs, IReadOnlyList<string> Findings);

/// <summary>The outcome of validating a rule as it is saved: the parsed rule (when it has no definition diagnostics), its
/// examples, and every diagnostic (the definition's, then each failing example's <c>RULE_EXAMPLE_FAILED</c>).</summary>
public sealed record RuleValidationResult(RuleDefinition? Rule, IReadOnlyList<RuleExample> Examples, IReadOnlyList<RuleDiagnostic> Diagnostics)
{
    public bool IsValid => Rule is not null && Diagnostics.Count == 0;
}

/// <summary>
/// FR-513, FR-514 (1.0.0): the engine API the rule endpoints build on. <see cref="Validate"/> checks a rule as it is saved
/// (its definition, then each example run against it: one whose findings differ is <c>RULE_EXAMPLE_FAILED</c> naming the
/// rule and example); <see cref="Test"/> runs a parsed rule on sample inputs with a trace of every formula (the rule
/// tester). Examples are tests, not behaviour: they aren't in a pack's snapshot or hash (§4.104).
/// </summary>
public static class RuleValidation
{
    /// <summary>The most examples a rule holds.</summary>
    public const int MaxExamples = Packs.PackLimits.MaxRuleExamples;

    /// <summary>Validates rule <paramref name="key"/>: its definition, then its examples (<paramref name="examplesJson"/>,
    /// a JSON array of <c>{ name, inputs, findings }</c>, or <c>null</c> for none).</summary>
    public static RuleValidationResult Validate(
        string key, UserPackRuleType type, string definitionJson, string? examplesJson, CancellationToken cancellationToken)
    {
        var parsed = RuleParser.Parse(key, type, definitionJson);
        var diagnostics = new List<RuleDiagnostic>(parsed.Diagnostics);
        var examples = ParseExamples(examplesJson, diagnostics);
        if (parsed.Rule is CheckRule rule && diagnostics.Count == 0)
        {
            foreach (var example in examples)
            {
                var found = CheckRuleEvaluator.Evaluate(rule, example.Inputs, cancellationToken).Findings;
                if (!found.SequenceEqual(example.Findings, StringComparer.Ordinal))
                {
                    diagnostics.Add(new RuleDiagnostic(RuleErrorCodes.ExampleFailed, $"examples.{example.Name}",
                        $"Rule '{key}' example '{example.Name}' expects {Describe(example.Findings)} but the rule finds {Describe(found)}."));
                }
            }
        }

        return new RuleValidationResult(parsed.Rule, examples, diagnostics);
    }

    /// <summary>FR-514: runs <paramref name="rule"/> on <paramref name="inputs"/> (a JSON object by input name) with a trace
    /// of each formula's value or error.</summary>
    public static CheckRuleResult Test(CheckRule rule, JsonElement inputs, CancellationToken cancellationToken) =>
        CheckRuleEvaluator.Evaluate(rule, inputs, cancellationToken, new RuleEvaluationOptions { Trace = true });

    /// <summary>The examples of <paramref name="examplesJson"/>, adding a <c>DEF_PARSE</c> diagnostic for each problem.</summary>
    public static IReadOnlyList<RuleExample> ParseExamples(string? examplesJson, List<RuleDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        if (string.IsNullOrWhiteSpace(examplesJson))
        {
            return [];
        }

        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(examplesJson);
            root = document.RootElement.Clone();
        }
        catch (JsonException e)
        {
            diagnostics.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "examples", "The examples aren't JSON: " + e.Message));
            return [];
        }

        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > MaxExamples)
        {
            diagnostics.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "examples", $"The examples are a list of at most {MaxExamples}."));
            return [];
        }

        var examples = new List<RuleExample>();
        var index = 0;
        foreach (var item in root.EnumerateArray())
        {
            var path = string.Create(CultureInfo.InvariantCulture, $"examples[{index++}]");
            var name = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var inputs = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("inputs", out var i) ? i : default;
            var findings = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("findings", out var f) ? f : default;
            if (string.IsNullOrWhiteSpace(name) || inputs.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined)
                || findings.ValueKind is not (JsonValueKind.Array or JsonValueKind.Undefined)
                || (findings.ValueKind == JsonValueKind.Array && findings.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String)))
            {
                diagnostics.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path, "An example is { name, inputs: { … }, findings: [text…] }."));
                continue;
            }

            if (examples.Any(e => e.Name == name))
            {
                diagnostics.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path + ".name", $"Example name '{name}' is used more than once."));
                continue;
            }

            examples.Add(new RuleExample(
                name!,
                inputs.ValueKind == JsonValueKind.Object ? inputs : EmptyObject(),
                findings.ValueKind == JsonValueKind.Array ? [.. findings.EnumerateArray().Select(x => x.GetString()!)] : []));
        }

        return examples;
    }

    private static JsonElement EmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static string Describe(IReadOnlyList<string> findings) =>
        findings.Count == 0 ? "no findings" : "[" + string.Join("; ", findings) + "]";
}
