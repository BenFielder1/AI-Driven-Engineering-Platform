using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>
/// FR-518 (1.0.0, §4.121's parity rule) and FR-621 (1.1.0, §4.130's relaxed parity): how the studio tests invoke the units
/// that became rules. Only the invocation changed: a test that built a guard or the render handler over a fake
/// <see cref="IStudioInputsSource"/> (and <see cref="ITopicHistorySource"/>) builds the rule's guard or handler here over the
/// same fakes (<see cref="Guard"/>, <see cref="Handler"/>), and a test that called the pure function calls its form here with
/// the same values (<see cref="BriefLimits"/>, <see cref="Check"/>). A <c>parse_error</c> input is
/// <see cref="DeclaredInputValues.ParseProblem"/> of the fake's content, <c>run</c> the context's run id and the history's
/// start, a <c>validator_warnings</c> input the fake's warnings, and a <c>from_runs</c> input the history's runs selected as
/// the engine selects them (<see cref="RunsInputRules.Select"/>). The rules are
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

    /// <summary>The check rule <paramref name="key"/> as a guard reading <paramref name="inputs"/> and
    /// <paramref name="history"/>.</summary>
    public static IGuard Guard(string key, IStudioInputsSource inputs, ITopicHistorySource? history = null) => new RuleGuard((CheckRule)Rule(key), inputs, history);

    /// <summary>The template <paramref name="key"/> as a stage handler reading <paramref name="inputs"/>.</summary>
    public static IStageHandler Handler(string key, IStudioInputsSource inputs) => new RuleHandler((RenderRule)Rule(key), inputs);

    /// <summary>The check rule <paramref name="key"/>'s findings for <paramref name="output"/> (the stage output) and the
    /// run's <paramref name="artifacts"/>.</summary>
    public static IReadOnlyList<string> Check(string key, string output, IReadOnlyDictionary<string, string> artifacts)
    {
        var inputs = new MapInputs(artifacts);
        var context = new GuardContext(MapInputs.RunId, Guid.Empty, "stage", ApprovalMode.Advisory,
            FactBag.Empty.With(new StageOutputFact("out", ArtifactFormat.Json, output)));
        return Guard(key, inputs).EvaluateAsync(context, Ct).GetAwaiter().GetResult().Reasons;
    }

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

    /// <summary>The declared inputs of <paramref name="rule"/> as the engine builds them, from <paramref name="inputs"/>,
    /// <paramref name="history"/> and the stage output.</summary>
    private static async Task<Result<JsonElement>> InputsAsync(
        RuleDefinition rule, IStudioInputsSource inputs, ITopicHistorySource? history, GuardContext? guard, Guid runId, StageOutputFact? output,
        CancellationToken cancellationToken)
    {
        var read = guard is not null && history is not null ? await history.ReadAsync(guard, cancellationToken) : null;
        if (history is not null && read is null)
        {
            return Result.Failure<JsonElement>(new DomainError(EngineErrorCodes.NotFound, "The run's history couldn't be read."));
        }

        var started = read?.StartedAt ?? DateTimeOffset.UnixEpoch;
        var data = new Dictionary<string, InputData>(StringComparer.Ordinal);
        foreach (var input in rule.Inputs?.Entries ?? [])
        {
            InputData? value = input.Kind switch
            {
                DeclaredInputKind.Output => new InputData.Text(output?.Content, ArtifactFormat.Json),
                DeclaredInputKind.Artifact => new InputData.Text(await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken), ArtifactFormat.Json),
                DeclaredInputKind.ParseError => new InputData.ParseFailure(
                    DeclaredInputValues.ParseProblem(input.Artifact!, await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken))),
                DeclaredInputKind.Run => new InputData.RunInfo(runId, started),
                DeclaredInputKind.ValidatorWarnings => new InputData.Warnings([.. (await inputs.ReadFactCheckWarningsAsync(runId, cancellationToken))
                    .Select(w => new ValidatorWarning(null, w.Path, w.Claim, w.Reason))]),
                DeclaredInputKind.FromRuns when read is not null => new InputData.Entries(
                    RunsInputRules.Select(input.FromRuns!, Candidates(read), runId, started.AddDays(1), started), ArtifactFormat.Json),
                DeclaredInputKind.FromRuns => null,
                _ => throw new NotSupportedException(string.Create(CultureInfo.InvariantCulture, $"The studio harness doesn't supply {input.Kind} inputs.")),
            };
            if (value is not null)
            {
                data[input.Name] = value;
            }
        }

        return DeclaredInputValues.Build(rule.Inputs ?? new DeclaredInputs([]), data);
    }

    /// <summary>The history's runs as <c>from_runs</c> candidates of <c>topic</c>.</summary>
    private static IEnumerable<RunsInputCandidate> Candidates(TopicHistory history) =>
        history.Others.Where(o => o.Topic is not null).Select(o => new RunsInputCandidate(
            o.RunId, StudioPack.PipelineId, o.Status, o.StartedAt,
            o.CompletedAt ?? (o.Status is GenericRunStatus.Completed or GenericRunStatus.Failed or GenericRunStatus.Cancelled ? o.StartedAt : null), o.Topic!)
        {
            Outcome = o.Outcome,
        });

    /// <summary>Fixed artifacts for <see cref="MapInputs.RunId"/>.</summary>
    private sealed class MapInputs(IReadOnlyDictionary<string, string> artifacts) : IStudioInputsSource
    {
        public static readonly Guid RunId = Guid.Parse("01900000-0000-7000-8000-0000000000ee");

        public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken) =>
            Task.FromResult(artifacts.GetValueOrDefault(artifactKey));

        public Task<IReadOnlyList<ScriptWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScriptWarning>>([]);
    }

    /// <summary>A check rule as the engine evaluates it where a guard is named.</summary>
    private sealed class RuleGuard(CheckRule rule, IStudioInputsSource inputs, ITopicHistorySource? history) : IGuard
    {
        public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, history, context, context.RunId, context.Facts.Get<StageOutputFact>(), cancellationToken);
            if (!resolved.IsSuccess)
            {
                return GuardResult.Fail($"{rule.Key}: {resolved.Error!.Message}");
            }

            return await new CheckRuleGuard(rule, StudioPack.PackId).EvaluateAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }

    /// <summary>A template as the engine runs it where a handler is named.</summary>
    private sealed class RuleHandler(RenderRule rule, IStudioInputsSource inputs) : IStageHandler
    {
        public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, null, null, context.RunId, null, cancellationToken);
            if (!resolved.IsSuccess)
            {
                return new StageHandlerResult(StageHandlerOutcome.Failed, resolved.Error!.Message) { ErrorCode = resolved.Error.Code };
            }

            return await new RenderStageHandler(rule, StudioPack.PackId).ExecuteAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }
}
