using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-514, FR-515, FR-516: running a computation's or data source's example. A computation runs on the example's inputs; a
/// data source runs on its inputs and <c>responses</c> (each request's response by name, in request order, the answer of
/// its fallback when it has one; no request is sent), then its <c>fail_when</c> and shape. The example passes when its <c>findings</c> are the stage error (none when it completes or waits)
/// and, when it gives an <c>output</c>, the output is that JSON value (maps compared by entries, numbers by value).
/// </summary>
internal static class RuleExamples
{
    /// <summary>The <c>RULE_EXAMPLE_FAILED</c> diagnostic of <paramref name="example"/>, or <c>null</c> when it passes.</summary>
    public static RuleDiagnostic? Check(RuleDefinition rule, RuleExample example, CancellationToken cancellationToken)
    {
        var (findings, output) = rule switch
        {
            ComputeRule compute => Run(compute, example, cancellationToken),
            FetchRule fetch => Run(fetch, example, cancellationToken),
            RenderRule render => Run(render, example, cancellationToken),
            _ => ([], null),
        };
        if (!findings.SequenceEqual(example.Findings, StringComparer.Ordinal))
        {
            return Failed(rule, example, $"expects {Describe(example.Findings)} but the rule gives {Describe(findings)}");
        }

        if (example.Output is { } expected && !(rule is RenderRule ? SameText(expected, output) : SameJson(expected, output)))
        {
            return Failed(rule, example, $"expects the output {Short(expected.GetRawText())} but the rule writes {Short(output ?? "nothing")}");
        }

        return null;
    }

    /// <summary>The place names <paramref name="names"/> a rule reads, taken from a sample's <paramref name="inputs"/>.</summary>
    public static IReadOnlyDictionary<string, FormulaValue>? PlaceOf(IReadOnlyList<string> names, JsonElement inputs)
    {
        if (names.Count == 0 || inputs.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var place = new Dictionary<string, FormulaValue>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            try
            {
                place[name] = inputs.TryGetProperty(name, out var value) ? FormulaValue.FromJson(value) : FormulaValue.Null;
            }
            catch (FormatException)
            {
                place[name] = FormulaValue.Null;
            }
        }

        return place;
    }

    private static (IReadOnlyList<string> Findings, string? Output) Run(ComputeRule rule, RuleExample example, CancellationToken cancellationToken)
    {
        var result = ComputeRuleEvaluator.Evaluate(rule, example.Inputs, PlaceOf(rule.PlaceNames, example.Inputs), null, cancellationToken);
        return result.State == ComputeState.Failed ? ([result.Message!], null) : ([], result.Output);
    }

    /// <summary>FR-618: a template rule's example: its <c>RENDER_FAILED</c> message as the one finding, else the document.</summary>
    internal static (IReadOnlyList<string> Findings, string? Output) Run(RenderRule rule, RuleExample example, CancellationToken cancellationToken)
    {
        var result = RenderRuleEvaluator.Evaluate(rule, example.Inputs, PlaceOf(rule.PlaceNames, example.Inputs), cancellationToken);
        return result.Completed ? ([], result.Output) : ([result.Message!], null);
    }

    /// <summary>FR-618: a document is compared as text: the expected output is a JSON string equal to it (or <c>null</c>
    /// for none).</summary>
    internal static bool SameText(JsonElement expected, string? output) =>
        output is null ? expected.ValueKind == JsonValueKind.Null : expected.ValueKind == JsonValueKind.String && expected.GetString() == output;

    internal static (IReadOnlyList<string> Findings, string? Output) Run(FetchRule rule, RuleExample example, CancellationToken cancellationToken)
    {
        var run = FetchEvaluation.Start(rule, example.Inputs, PlaceOf(rule.PlaceNames, example.Inputs), cancellationToken);
        for (var i = 0; i < rule.Requests.Count && run.Error is null; i++)
        {
            var name = rule.Requests[i].Name;
            run.Plan(i, "https://example.invalid");
            if (run.Refused is { } refused)
            {
                return ([refused], null);
            }

            if (run.Error is not null)
            {
                break;
            }

            var given = example.Responses is { ValueKind: JsonValueKind.Object } responses && responses.TryGetProperty(name, out var body) ? body : (JsonElement?)null;
            if (given is not { } response || !run.AddResponse(name, response.GetRawText()))
            {
                return ([$"{rule.Key}: the example has no JSON response '{name}'"], null);
            }
        }

        // FR-619: fail_when, over the inputs and every response, before the shape.
        if (run.Failure() is { } failure)
        {
            return ([failure.Message], null);
        }

        var output = run.Error is null ? run.Output() : null;
        return run.ErrorMessage is { } error ? ([error], null) : ([], output);
    }

    internal static bool SameJson(JsonElement expected, string? output)
    {
        if (output is null)
        {
            return expected.ValueKind == JsonValueKind.Null;
        }

        try
        {
            return FormulaValue.FromJson(expected).Equals(FormulaValue.FromJson(output));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static RuleDiagnostic Failed(RuleDefinition rule, RuleExample example, string message) =>
        new(RuleErrorCodes.ExampleFailed, $"examples.{example.Name}", $"Rule '{rule.Key}' example '{example.Name}' {message}.");

    private static string Describe(IReadOnlyList<string> findings) =>
        findings.Count == 0 ? "no findings" : "[" + string.Join("; ", findings) + "]";

    private static string Short(string json) => json.Length > 300 ? json[..299] + "…" : json;
}
