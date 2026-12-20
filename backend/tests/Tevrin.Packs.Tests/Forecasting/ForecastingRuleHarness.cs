using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-414, §4.94: the <c>consensus</c> the <c>combine</c> computation wrote, read back for the tests' assertions
/// (the numbers keep their written places, so <c>0.420</c> stays <c>0.420</c>).</summary>
internal sealed record ConsensusOutput(decimal Probability, decimal Spread, decimal Edge, string Stance, bool Disagreement, string Json)
{
    public string ToJson() => Json;

    public static ConsensusOutput Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new ConsensusOutput(
            root.GetProperty("probability").GetDecimal(),
            root.GetProperty("spread").GetDecimal(),
            root.GetProperty("edge").GetDecimal(),
            root.GetProperty("stance").GetString()!,
            root.GetProperty("disagreement").GetBoolean(),
            json);
    }
}

/// <summary>
/// FR-518 (1.0.0, §4.121's parity rule): how the forecasting tests invoke the units that became rules. Only the invocation
/// changed: a test that built a guard or handler over a fake <see cref="IForecastingInputsSource"/> builds the rule's guard
/// or handler here over the same fake (<see cref="Guard"/>, <see cref="Handler"/>), and a test that called the pure function
/// calls its form here with the same values (<see cref="MarketOpen"/>, <see cref="Combine"/>, <see cref="SpreadWarning"/>).
/// The rules are the pack's embedded rule files, loaded as the registry loads them (their examples run); they run as the
/// engine runs them (<see cref="CheckRuleGuard"/>, <see cref="ComputeStageHandler"/>) over the inputs they declare, built as
/// the engine builds them (<see cref="DeclaredInputValues.Build"/>): an artifact input is the fake's content for the key
/// (parsed as JSON), the <c>output</c> input the stage output fact's content, <c>aggregate</c> the context's aggregate list,
/// and <c>run</c> the context's run id with the fake's start (<c>null</c> when the fake has none, which the engine never
/// gives). A missing required input fails a handler with <c>SOURCE_ARTIFACT_MISSING</c>, as the engine fails the stage.
/// </summary>
internal static class ForecastingRuleHarness
{
    private static readonly PackRuleSet Rules = Load();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The pack's rule <paramref name="key"/>.</summary>
    public static RuleDefinition Rule(string key) =>
        Rules.Find(key) ?? throw new InvalidOperationException($"The forecasting pack has no valid rule '{key}': {Rules.Invalid.GetValueOrDefault(key)}");

    /// <summary>The check rule <paramref name="key"/> as a guard reading <paramref name="inputs"/>.</summary>
    public static IGuard Guard(string key, FakeInputs inputs) => new RuleGuard((CheckRule)Rule(key), inputs);

    /// <summary>The check rule <paramref name="key"/>'s full result (findings, error and steps) with <paramref name="output"/>
    /// as the stage output.</summary>
    public static CheckRuleResult Evaluate(string key, FakeInputs inputs, string? output)
    {
        var rule = (CheckRule)Rule(key);
        var facts = output is null ? FactBag.Empty : FactBag.Empty.With(new StageOutputFact("out", ArtifactFormat.Json, output));
        var resolved = InputsAsync(rule, inputs, Guid.CreateVersion7(), facts, Ct).GetAwaiter().GetResult();
        return CheckRuleEvaluator.Evaluate(rule, resolved.IsSuccess ? resolved.Value : throw new InvalidOperationException(resolved.Error!.Message), Ct);
    }

    /// <summary>The computation <paramref name="key"/> as a stage handler reading <paramref name="inputs"/>.</summary>
    public static IStageHandler Handler(string key, FakeInputs inputs) => new RuleHandler((ComputeRule)Rule(key), inputs);

    /// <summary>
    /// FR-620, FR-621 (1.1.0): the computation <paramref name="key"/> whose inputs name data sources, as the engine runs it:
    /// each data source sends its requests through <paramref name="transport"/> (the fake hosts; nothing leaves the test) to
    /// the pack's <c>BASE_URL</c> (its default, Polymarket's Gamma API), and <c>now</c> is <paramref name="now"/>.
    /// </summary>
    public static IStageHandler FetchHandler(string key, FakeInputs inputs, IHttpToolTransport transport, DateTimeOffset now)
    {
        var registry = new PipelineRegistry([new ForecastingPack()], [], Array.Empty<JobHandlerRegistration>());
        var secrets = new OfficialPackSecrets([new OfficialSecretFallback(ForecastingPack.PackId, "BASE_URL", "MarketData:Polymarket:BaseUrl", GammaBase)]);
        var runner = new DataSourceRunner(new PublicResolver(), transport, Options.Create(new HttpToolOptions()), TimeProvider.System, NullLogger<DataSourceRunner>.Instance);
        // The engine database is only read for a user pack's secrets; an official pack's come from configuration.
        var handlers = new RuleStageHandlers(registry, null!, secrets, runner);
        return new RuleHandler((ComputeRule)Rule(key), inputs, now, handlers.Bind(ForecastingPack.PackId, Rule(key)));
    }

    /// <summary>The Gamma API's public base, the forecasting pack's <c>BASE_URL</c> default.</summary>
    public const string GammaBase = "https://gamma-api.polymarket.com";

    /// <summary><c>market-open</c>'s findings for a stored <c>market</c> on a run started at <paramref name="started"/>.</summary>
    public static IReadOnlyList<string> MarketOpen(string market, DateTimeOffset started) =>
        CheckRuleEvaluator.Evaluate((CheckRule)Rule(ForecastingRules.MarketOpen), Element(new JsonObject
        {
            ["market"] = JsonNode.Parse(market),
            ["run"] = Run(Guid.CreateVersion7(), started),
        }), Ct).Findings;

    /// <summary><c>combine</c>'s <c>consensus</c> for an aggregate list and a Yes price.</summary>
    public static ConsensusOutput Combine(AggregateListFact list, decimal yesPrice)
    {
        ArgumentNullException.ThrowIfNull(list);
        var result = ComputeRuleEvaluator.Evaluate((ComputeRule)Rule(ForecastingRules.Combine), Element(new JsonObject
        {
            ["forecasts"] = Items(list),
            ["price"] = new JsonObject { ["yesPrice"] = JsonValue.Create(yesPrice) },
        }), null, null, Ct);
        return ConsensusOutput.Read(result.Output ?? throw new InvalidOperationException($"combine ended {result.State}: {result.Message}"));
    }

    /// <summary><c>spread</c>'s warning for an aggregate list, or <c>null</c>.</summary>
    public static string? SpreadWarning(AggregateListFact list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var findings = CheckRuleEvaluator.Evaluate((CheckRule)Rule(ForecastingRules.Spread), Element(new JsonObject { ["forecasts"] = Items(list) }), Ct).Findings;
        return findings.Count == 0 ? null : Assert.Single(findings);
    }

    private static PackRuleSet Load()
    {
        var registration = new PackRegistration(ForecastingPack.PackId);
        new ForecastingPack().Register(registration);
        var rules = PackRuleSet.Load(registration.Rules);
        return rules.FileErrors.Count == 0
            ? rules
            : throw new InvalidOperationException(string.Join(" | ", rules.FileErrors.Select(e => $"{e.File}: {e.Error}")));
    }

    private static JsonElement Element(JsonNode node) => JsonSerializer.SerializeToElement(node);

    private static JsonObject Run(Guid runId, DateTimeOffset started) =>
        new() { ["id"] = runId.ToString(), ["startedAt"] = DeclaredInputValues.Time(started) };

    /// <summary>An aggregate list as the engine passes it (<c>{ label, content }</c>, an object's content parsed).</summary>
    private static JsonNode Items(AggregateListFact list) =>
        JsonNode.Parse(JsonSerializer.Serialize(Build(new DeclaredInputs([new DeclaredInput("forecasts", DeclaredInputKind.Aggregate)]),
            new Dictionary<string, InputData>(StringComparer.Ordinal) { ["forecasts"] = new InputData.Entries(list.Items, null) })
            .GetProperty("forecasts")))!;

    private static JsonElement Build(DeclaredInputs declared, Dictionary<string, InputData> data)
    {
        var built = DeclaredInputValues.Build(declared, data);
        return built.IsSuccess ? built.Value : throw new InvalidOperationException(built.Error!.Message);
    }

    /// <summary>The rule's declared inputs as the engine builds them, from <paramref name="inputs"/> and the context.</summary>
    private static async Task<Result<JsonElement>> InputsAsync(
        RuleDefinition rule, FakeInputs inputs, Guid runId, FactBag facts, CancellationToken cancellationToken, DateTimeOffset? now = null)
    {
        var declared = rule.Inputs ?? new DeclaredInputs([]);
        var data = new Dictionary<string, InputData>(StringComparer.Ordinal);
        DeclaredInput? noStart = null;
        foreach (var input in declared.Entries)
        {
            switch (input.Kind)
            {
                case DeclaredInputKind.Output:
                    data[input.Name] = new InputData.Text(facts.Get<StageOutputFact>()?.Content, ArtifactFormat.Json);
                    break;
                case DeclaredInputKind.Artifact:
                    data[input.Name] = new InputData.Text(await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken), ArtifactFormat.Json);
                    break;
                case DeclaredInputKind.ParseError:
                    data[input.Name] = new InputData.ParseFailure(
                        DeclaredInputValues.ParseProblem(input.Artifact!, await inputs.ReadArtifactAsync(runId, input.Artifact!, cancellationToken)));
                    break;
                case DeclaredInputKind.Aggregate:
                    data[input.Name] = new InputData.Entries(facts.Get<AggregateListFact>()?.Items ?? [], null);
                    break;
                case DeclaredInputKind.Run when inputs.Started is { } started:
                    data[input.Name] = new InputData.RunInfo(runId, started);
                    break;
                case DeclaredInputKind.Run:
                    noStart = input;
                    break;
                case DeclaredInputKind.Now:
                    data[input.Name] = new InputData.Clock(now ?? throw new InvalidOperationException($"{rule.Key} reads now: give the harness a clock."));
                    break;
                case DeclaredInputKind.Fetch:
                    // FR-620: filled in by the computation's stage once its data source has run.
                    data[input.Name] = new InputData.Pending();
                    break;
                default:
                    throw new NotSupportedException($"The forecasting harness doesn't supply {input.Kind} inputs.");
            }
        }

        if (noStart is null)
        {
            return DeclaredInputValues.Build(declared, data);
        }

        // The fake has no start: the rule reads run as null (the engine always has one).
        var others = DeclaredInputValues.Build(new DeclaredInputs([.. declared.Entries.Where(e => e != noStart)]), data);
        if (!others.IsSuccess)
        {
            return others;
        }

        var values = JsonNode.Parse(others.Value.GetRawText())!.AsObject();
        values[noStart.Name] = null;
        return Result.Success(Element(values));
    }

    /// <summary>A check rule as the engine evaluates it where a guard is named.</summary>
    private sealed class RuleGuard(CheckRule rule, FakeInputs inputs) : IGuard
    {
        public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, context.RunId, context.Facts, cancellationToken);
            if (!resolved.IsSuccess)
            {
                throw new InvalidOperationException($"{rule.Key}: {resolved.Error!.Message}");
            }

            return await new CheckRuleGuard(rule, ForecastingPack.PackId).EvaluateAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }

    /// <summary>A computation as the engine runs it where a handler is named (<paramref name="bound"/>: the engine's binding,
    /// which runs its data sources first).</summary>
    private sealed class RuleHandler(ComputeRule rule, FakeInputs inputs, DateTimeOffset? now = null, IStageHandler? bound = null) : IStageHandler
    {
        public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
        {
            var resolved = await InputsAsync(rule, inputs, context.RunId, context.Facts, cancellationToken, now);
            if (!resolved.IsSuccess)
            {
                return new StageHandlerResult(StageHandlerOutcome.Failed, resolved.Error!.Message) { ErrorCode = resolved.Error.Code };
            }

            var handler = bound ?? new ComputeStageHandler(rule, ForecastingPack.PackId);
            return await handler.ExecuteAsync(context with { Facts = context.Facts.With(new DeclaredInputsFact(resolved.Value)) }, cancellationToken);
        }
    }

    /// <summary>Every host resolves to a public documentation address (no lookup leaves the test).</summary>
    private sealed class PublicResolver : IHostAddressResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
    }
}
