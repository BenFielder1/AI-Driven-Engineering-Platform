using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>FR-514: a rule example: a name, sample input values (a JSON object by input name) and the findings it expects
/// (a check rule; empty: it expects none). FR-515, FR-516: a computation's or data source's example may give the
/// <see cref="Output"/> it expects (compared as JSON values; its <see cref="Findings"/> are its stage error, if any), and a
/// data source's gives each request's <see cref="Responses"/> by name (no request is sent).</summary>
public sealed record RuleExample(string Name, JsonElement Inputs, IReadOnlyList<string> Findings)
{
    public JsonElement? Output { get; init; }

    public JsonElement? Responses { get; init; }
}

/// <summary>The outcome of validating a rule as it is saved: the parsed rule (when it has no definition diagnostics), its
/// examples, and every diagnostic (the definition's, then each failing example's <c>RULE_EXAMPLE_FAILED</c>).</summary>
public sealed record RuleValidationResult(RuleDefinition? Rule, IReadOnlyList<RuleExample> Examples, IReadOnlyList<RuleDiagnostic> Diagnostics)
{
    public bool IsValid => Rule is not null && Diagnostics.Count == 0;
}

/// <summary>
/// FR-513, FR-514 (1.0.0): the engine API the rule endpoints build on. <see cref="Validate"/> checks a rule as it is saved
/// (its definition, then each example run against it: one whose findings differ is <c>RULE_EXAMPLE_FAILED</c> naming the
/// rule and example); <c>Test</c> runs a parsed rule on sample inputs with a trace of every formula (the rule
/// tester). Examples are tests, not behaviour: they aren't in a pack's snapshot or hash (§4.104).
/// </summary>
public static class RuleValidation
{
    /// <summary>The most examples a rule holds.</summary>
    public const int MaxExamples = Packs.PackLimits.MaxRuleExamples;

    /// <summary>Validates rule <paramref name="key"/>: its definition, then its examples (<paramref name="examplesJson"/>,
    /// a JSON array of <c>{ name, inputs, findings }</c>, or <c>null</c> for none).</summary>
    public static RuleValidationResult Validate(
        string key, UserPackRuleType type, string definitionJson, string? examplesJson, CancellationToken cancellationToken, RuleOrigin origin = RuleOrigin.User)
    {
        var parsed = RuleParser.Parse(key, type, definitionJson, origin);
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
        else if (parsed.Rule is { } other && diagnostics.Count == 0)
        {
            diagnostics.AddRange(examples.Select(e => RuleExamples.Check(other, e, cancellationToken)).OfType<RuleDiagnostic>());
        }

        return new RuleValidationResult(parsed.Rule, examples, diagnostics);
    }

    /// <summary>FR-514: runs <paramref name="rule"/> on <paramref name="inputs"/> (a JSON object by input name) with a trace
    /// of each formula's value or error.</summary>
    public static CheckRuleResult Test(CheckRule rule, JsonElement inputs, CancellationToken cancellationToken) =>
        CheckRuleEvaluator.Evaluate(rule, inputs, cancellationToken, new RuleEvaluationOptions { Trace = true });

    /// <summary>FR-514, FR-515: runs a computation on <paramref name="inputs"/> (its place names, <c>item</c>, <c>index</c>
    /// and <c>items</c>, read from them too) with a trace of each formula; the result carries the computed output.</summary>
    public static ComputeRuleResult Test(ComputeRule rule, JsonElement inputs, CancellationToken cancellationToken) =>
        ComputeRuleEvaluator.Evaluate(rule, inputs, RuleExamples.PlaceOf(rule.PlaceNames, inputs), null, cancellationToken, new RuleEvaluationOptions { Trace = true });

    /// <summary>FR-514, FR-618: fills in a template rule on <paramref name="inputs"/> (its place names read from them too)
    /// with a trace of each formula: the rule tester and the Rules page's live preview.</summary>
    public static RenderRuleResult Test(RenderRule rule, JsonElement inputs, CancellationToken cancellationToken) =>
        RenderRuleEvaluator.Evaluate(rule, inputs, RuleExamples.PlaceOf(rule.PlaceNames, inputs), cancellationToken, new RuleEvaluationOptions { Trace = true });

    /// <summary>FR-618: whether a document is the expected text (a JSON string); no expectation always matches.</summary>
    public static bool SameText(JsonElement? expected, string? output) => expected is not { } value || RuleExamples.SameText(value, output);

    /// <summary>FR-514, FR-516: runs a data source's saved example offline (its <c>responses</c> stand in for the requests):
    /// the stage error as findings (none when it completes) and the output.</summary>
    public static (IReadOnlyList<string> Findings, string? Output) RunExample(FetchRule rule, RuleExample example, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(example);
        return RuleExamples.Run(rule, example, cancellationToken);
    }

    /// <summary>Whether <paramref name="output"/> is the <paramref name="expected"/> JSON value (maps by entries, numbers by
    /// value); no expectation always matches.</summary>
    public static bool SameOutput(JsonElement? expected, string? output) => expected is not { } value || RuleExamples.SameJson(value, output);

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
            var output = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("output", out var o) ? o : (JsonElement?)null;
            var responses = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("responses", out var r) ? r : (JsonElement?)null;
            if (string.IsNullOrWhiteSpace(name) || inputs.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined)
                || findings.ValueKind is not (JsonValueKind.Array or JsonValueKind.Undefined)
                || (findings.ValueKind == JsonValueKind.Array && findings.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String))
                || responses is { ValueKind: not JsonValueKind.Object })
            {
                diagnostics.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path,
                    "An example is { name, inputs: { … }, findings: [text…] }, with output: … and (a data source) responses: { … } when it has them."));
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
                findings.ValueKind == JsonValueKind.Array ? [.. findings.EnumerateArray().Select(x => x.GetString()!)] : [])
            {
                Output = output,
                Responses = responses,
            });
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
