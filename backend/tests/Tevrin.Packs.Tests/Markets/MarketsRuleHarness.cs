using System.Text.Json;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>
/// FR-518 (1.0.0, §4.121's parity rule): how the markets tests invoke the units that became rules. Only the invocation
/// changed: a test that built a guard or handler over a fake <see cref="IMarketsInputsSource"/> builds the rule's guard or
/// handler here over the same fake (<see cref="Guard"/>, <see cref="Handler"/>), and a test that called the pure function
/// calls its form here with the same values as stored JSON (<see cref="Universe"/>, <see cref="Record"/>). The rules are the
/// pack's embedded rule files, loaded as the registry loads them (their examples run); they run as the engine runs them
/// (<see cref="CheckRuleGuard"/>, <see cref="ComputeStageHandler"/>) over the inputs they declare, built as the engine builds
/// them (<see cref="DeclaredInputValues.Build"/>): an artifact input is the fake's content for the key (parsed as JSON), and
/// <c>run</c> the context's run id with the fake's start (no markets rule reads the start). Every artifact input of the
/// markets rules is optional, so a missing one is <c>null</c>, as the engine passes it.
/// </summary>
internal static class MarketsRuleHarness
{
    private static readonly PackRuleSet Rules = Load();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The pack's rule <paramref name="key"/>.</summary>
    public static RuleDefinition Rule(string key) =>
        Rules.Find(key) ?? throw new InvalidOperationException($"The markets pack has no valid rule '{key}': {Rules.Invalid.GetValueOrDefault(key)}");

    /// <summary>The check rule <paramref name="key"/> as a guard reading <paramref name="inputs"/>.</summary>
    public static IGuard Guard(string key, FakeInputs inputs) => new RuleGuard((CheckRule)Rule(key), inputs);

    /// <summary>The computation <paramref name="key"/> as a stage handler reading <paramref name="inputs"/>.</summary>
    public static IStageHandler Handler(string key, FakeInputs inputs) => new RuleHandler((ComputeRule)Rule(key), inputs);

    /// <summary><c>universe</c>'s findings for a stored <c>price_snapshot</c> and <c>desk_profile</c> (<c>null</c>: none
    /// pinned, which 0.9.0 read as the default profile).</summary>
    public static IReadOnlyList<string> Universe(string snapshot, string? profile)
    {
        var rule = (CheckRule)Rule(MarketsRules.Universe);
        var artifacts = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [MarketsArtifacts.PriceSnapshot] = snapshot,
            [MarketsArtifacts.DeskProfile] = profile,
        };
        return CheckRuleEvaluator.Evaluate(rule, Values(rule, artifacts, Guid.CreateVersion7(), null, null), Ct).Findings;
    }

    /// <summary><c>record</c>'s <c>decision_record</c> for a stored <c>proposal</c>, <c>price_snapshot</c> and
    /// <c>research_request</c> on run <paramref name="runId"/>.</summary>
    public static string Record(string proposal, string snapshot, string request, Guid runId)
    {
        var result = RecordResult(proposal, snapshot, request, runId);
        return result.Output ?? throw new InvalidOperationException($"record ended {result.State}: {result.Message}");
    }

    /// <summary><c>record</c>'s whole result (a failure's message included); a <c>null</c> artefact is one the run lacks.</summary>
    public static ComputeRuleResult RecordResult(string? proposal, string? snapshot, string? request, Guid runId)
    {
        var rule = (ComputeRule)Rule(MarketsRules.Record);
        var artifacts = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [MarketsArtifacts.Proposal] = proposal,
            [MarketsArtifacts.PriceSnapshot] = snapshot,
            [MarketsArtifacts.ResearchRequest] = request,
        };
        return ComputeRuleEvaluator.Evaluate(rule, Values(rule, artifacts, runId, null, null), null, null, Ct);
    }

    private static PackRuleSet Load()
    {
        var registration = new PackRegistration(MarketsPack.PackId);
        new MarketsPack().Register(registration);
        var rules = PackRuleSet.Load(registration.Rules);
        return rules.FileErrors.Count == 0
            ? rules
            : throw new InvalidOperationException(string.Join(" | ", rules.FileErrors.Select(e => $"{e.File}: {e.Error}")));
    }

    /// <summary>The rule's declared inputs as the engine builds them, from <paramref name="inputs"/> and the context.</summary>
    private static async Task<JsonElement> InputsAsync(RuleDefinition rule, FakeInputs inputs, Guid runId, FactBag facts, CancellationToken cancellationToken)
    {
        var artifacts = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in (rule.Inputs?.Entries ?? []).Where(e => e.Kind is DeclaredInputKind.Artifact or DeclaredInputKind.ParseError).Select(e => e.Artifact!).Distinct(StringComparer.Ordinal))
        {
            artifacts[key] = await inputs.ReadArtifactAsync(runId, key, cancellationToken);
        }

        return Values(rule, artifacts, runId, inputs.Started, facts.Get<StageOutputFact>()?.Content);
    }

    /// <summary>The rule's declared inputs built as the engine builds them (<see cref="DeclaredInputValues.Build"/>): an
    /// artifact input from <paramref name="artifacts"/> by key (parsed as JSON), <c>output</c> from <paramref name="output"/>,
    /// and <c>run</c> from <paramref name="runId"/> (the engine always has the start; no markets rule reads it).</summary>
    private static JsonElement Values(RuleDefinition rule, IReadOnlyDictionary<string, string?> artifacts, Guid runId, DateTimeOffset? started, string? output)
    {
        var declared = rule.Inputs ?? new DeclaredInputs([]);
        var data = new Dictionary<string, InputData>(StringComparer.Ordinal);
        foreach (var input in declared.Entries)
        {
            data[input.Name] = input.Kind switch
            {
                DeclaredInputKind.Output => new InputData.Text(output, ArtifactFormat.Json),
                DeclaredInputKind.Artifact => new InputData.Text(artifacts.GetValueOrDefault(input.Artifact!), ArtifactFormat.Json),
                DeclaredInputKind.Run => new InputData.RunInfo(runId, started ?? DateTimeOffset.UnixEpoch),
                DeclaredInputKind.ParseError => new InputData.ParseFailure(DeclaredInputValues.ParseProblem(input.Artifact!, artifacts.GetValueOrDefault(input.Artifact!))),
                _ => throw new NotSupportedException($"The markets harness doesn't supply {input.Kind} inputs."),
            };
        }

        var built = DeclaredInputValues.Build(declared, data);
        return built.IsSuccess ? built.Value : throw new InvalidOperationException($"{rule.Key}: {built.Error!.Message}");
    }

    /// <summary>A check rule as the engine evaluates it where a guard is named.</summary>
    private sealed class RuleGuard(CheckRule rule, FakeInputs inputs) : IGuard
    {
        public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
        {
            var values = await InputsAsync(rule, inputs, context.RunId, context.Facts, cancellationToken);
            return await new CheckRuleGuard(rule, MarketsPack.PackId).EvaluateAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(values)) }, cancellationToken);
        }
    }

    /// <summary>A computation as the engine runs it where a handler is named.</summary>
    private sealed class RuleHandler(ComputeRule rule, FakeInputs inputs) : IStageHandler
    {
        public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
        {
            var values = await InputsAsync(rule, inputs, context.RunId, context.Facts, cancellationToken);
            return await new ComputeStageHandler(rule, MarketsPack.PackId).ExecuteAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(values)) }, cancellationToken);
        }
    }
}
