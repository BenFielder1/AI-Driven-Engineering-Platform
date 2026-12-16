using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>
/// FR-518 (1.0.0, §4.121's parity rule): how the studio tests invoke the units that became rules. Only the invocation
/// changed: a test that built a guard over a fake <see cref="IStudioInputsSource"/> builds the rule's guard here over the
/// same fake (<see cref="Guard"/>), and a test that called the pure function calls its form here with the same values
/// (<see cref="BriefLimits"/>). The rules are
/// the pack's embedded rule files, loaded as the registry loads them (their examples run); they run as the engine runs them
/// (<see cref="CheckRuleGuard"/>) over the inputs they declare, built as the engine builds them
/// (<see cref="DeclaredInputValues.Build"/>): an artifact input is the fake's content for the key (parsed as JSON), and the
/// <c>output</c> input the stage output fact's content.
/// </summary>
internal static class StudioRuleHarness
{
    private static readonly PackRuleSet Rules = Load();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The pack's rule <paramref name="key"/>.</summary>
    public static RuleDefinition Rule(string key) =>
        Rules.Find(key) ?? throw new InvalidOperationException($"The studio pack has no valid rule '{key}': {Rules.Invalid.GetValueOrDefault(key)}");

    /// <summary>The check rule <paramref name="key"/> as a guard reading <paramref name="inputs"/>.</summary>
    public static IGuard Guard(string key, IStudioInputsSource inputs) => new RuleGuard((CheckRule)Rule(key), inputs);

    /// <summary><c>brief-limits</c>' findings for a content brief.</summary>
    public static IReadOnlyList<string> BriefLimits(ContentBrief brief) =>
        Findings(StudioRules.BriefLimits, new JsonObject { ["brief"] = Json(brief) });

    private static PackRuleSet Load()
    {
        var registration = new PackRegistration(StudioPack.PackId);
        new StudioPack().Register(registration);
        var rules = PackRuleSet.Load(registration.Rules);
        return rules.FileErrors.Count == 0
            ? rules
            : throw new InvalidOperationException(string.Join(" | ", rules.FileErrors.Select(e => $"{e.File}: {e.Error}")));
    }

    private static IReadOnlyList<string> Findings(string key, JsonObject inputs) =>
        CheckRuleEvaluator.Evaluate((CheckRule)Rule(key), Element(inputs), Ct).Findings;

    private static JsonElement Element(JsonNode node) => JsonSerializer.SerializeToElement(node);

    private static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v))]);

    private static JsonObject Json(ContentBrief brief)
    {
        var json = new JsonObject
        {
            ["sources"] = new JsonArray([.. brief.Sources.Select(s => (JsonNode)new JsonObject
            {
                ["id"] = s.Id,
                ["title"] = s.Title,
                ["url"] = s.Url,
                ["publishedAt"] = s.PublishedAt,
                ["text"] = s.Text,
            })]),
            ["allowRepeat"] = brief.AllowRepeat,
        };
        if (brief.TargetMinutes is { } target)
        {
            json["targetMinutes"] = target;
        }

        return json;
    }

    /// <summary>The declared inputs of <paramref name="rule"/> as the engine builds them, from <paramref name="inputs"/>
    /// and the stage output.</summary>
    private static async Task<Result<JsonElement>> InputsAsync(
        RuleDefinition rule, IStudioInputsSource inputs, Guid runId, StageOutputFact? output, CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, InputData>(StringComparer.Ordinal);
        foreach (var input in rule.Inputs?.Entries ?? [])
        {
            data[input.Name] = input.Kind switch
            {
                DeclaredInputKind.Output => new InputData.Text(output?.Content, ArtifactFormat.Json),
                DeclaredInputKind.Artifact => new InputData.Text(await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken), ArtifactFormat.Json),
                _ => throw new NotSupportedException(string.Create(CultureInfo.InvariantCulture, $"The studio harness doesn't supply {input.Kind} inputs.")),
            };
        }

        return DeclaredInputValues.Build(rule.Inputs ?? new DeclaredInputs([]), data);
    }

    /// <summary>A check rule as the engine evaluates it where a guard is named.</summary>
    private sealed class RuleGuard(CheckRule rule, IStudioInputsSource inputs) : IGuard
    {
        public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, context.RunId, context.Facts.Get<StageOutputFact>(), cancellationToken);
            if (!resolved.IsSuccess)
            {
                throw new InvalidOperationException($"{rule.Key}: {resolved.Error!.Message}");
            }

            return await new CheckRuleGuard(rule, StudioPack.PackId).EvaluateAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }
}
