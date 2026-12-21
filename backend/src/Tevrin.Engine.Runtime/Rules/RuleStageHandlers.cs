using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Runtime.Rules;

/// <summary>
/// FR-515, FR-516 (1.0.0, §4.120): binds a <c>compute:</c> or <c>fetch:</c> reference of a run's definition to the rule of the
/// run's pack (a user pack's from its pinned version's snapshot, an official pack's from the rule files it registered;
/// nothing in an artefact chooses it, FR-521) and runs it as an <see cref="IStageHandler"/>, so the stage stores its output,
/// waits and records outcomes exactly as a handler stage does. <see cref="Inputs"/> are the inputs the rule declares, which
/// the run driver resolves into the handler's <see cref="DeclaredInputsFact"/>.
/// </summary>
public sealed class RuleStageHandlers(
    PipelineRegistry registry,
    IEngineDbContext db,
    OfficialPackSecrets officialSecrets,
    DataSourceRunner dataSources,
    UserPackVersionCache? userPacks = null,
    IPackSecretSource? packSecrets = null)
{
    /// <summary>The rule <paramref name="handler"/> names in pack <paramref name="packId"/>, or <c>null</c> when it isn't a
    /// rule reference or the pack has no such rule of that type.</summary>
    public RuleDefinition? Find(string? packId, string handler)
    {
        if (packId is null || RuleHandlers.Parse(handler) is not { } reference)
        {
            return null;
        }

        var rules = UserPackIds.IsUserPack(packId)
            ? userPacks is not null && userPacks.TryGet(packId, out var version) ? version.Rules : PackRuleSet.Empty
            : registry.RulesOf(packId);
        return rules.Find(reference.Key) is { } rule && rule.Type == reference.Type ? rule : null;
    }

    /// <summary>The inputs the rule <paramref name="handler"/> names declares, or <paramref name="declared"/> (a compiled
    /// handler's own <c>inputs:</c>) when it names none.</summary>
    public DeclaredInputs? Inputs(string? packId, string? handler, DeclaredInputs? declared) =>
        handler is not null && RuleHandlers.IsRule(handler) ? Find(packId, handler)?.Inputs : declared;

    /// <summary>The handler that runs <paramref name="rule"/> for pack <paramref name="packId"/>.</summary>
    public IStageHandler Bind(string packId, RuleDefinition rule) => rule switch
    {
        ComputeRule compute => new ComputeStageHandler(compute, packId, this),
        FetchRule fetch => new FetchStageHandler(fetch, packId, this),
        RenderRule render => new RenderStageHandler(render, packId),
        _ => throw new ArgumentException($"Rule '{rule.Key}' isn't a computation, data source or template.", nameof(rule)),
    };

    /// <summary>FR-620: the data source <paramref name="key"/> of pack <paramref name="packId"/>, or <c>null</c>.</summary>
    internal FetchRule? FindFetch(string packId, string key) => Find(packId, RuleHandlers.Name(UserPackRuleType.Fetch, key)) as FetchRule;

    /// <summary>The secrets a data source of <paramref name="packId"/> uses for run <paramref name="runId"/>: a user pack's
    /// from its pack, confirmed per host (§4.122); an official pack's from configuration (FR-517).</summary>
    internal async Task<DataSourceSecrets> SecretsAsync(string packId, Guid runId, CancellationToken cancellationToken, string? ruleKey = null)
    {
        if (!UserPackIds.IsUserPack(packId))
        {
            return new DataSourceSecrets(officialSecrets.LookupFor(packId), ConfirmHosts: false);
        }

        // FR-624 (1.1.0): a project copy's kept official data source runs as the official pack's, with the operator's secrets.
        if (ruleKey is not null && userPacks is not null && userPacks.TryGet(packId, out var version)
            && version.Official is { } official && official.DataSources.Contains(ruleKey))
        {
            return new DataSourceSecrets(officialSecrets.LookupFor(official.PackId), ConfirmHosts: false);
        }

        var run = packSecrets is null ? null : await db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        PackSecretLookup lookup = (names, token) => run is null
            ? Task.FromResult<IReadOnlyDictionary<string, PackSecretValue>>(new Dictionary<string, PackSecretValue>(StringComparer.Ordinal))
            : packSecrets!.GetAsync(run, names, token);
        return new DataSourceSecrets(lookup, ConfirmHosts: true);
    }

    internal DataSourceRunner DataSources => dataSources;

    /// <summary>The place names a map item or reduce step supplies: <c>item</c> (parsed when it is JSON) and <c>index</c>;
    /// <c>items</c> (<c>[{ label, content }]</c>, content parsed when it is JSON).</summary>
    internal static IReadOnlyDictionary<string, FormulaValue> PlaceOf(FactBag facts)
    {
        var place = new Dictionary<string, FormulaValue>(StringComparer.Ordinal);
        if (facts.Get<MapItemFact>() is { } item)
        {
            place[RuleScopeNames.Item] = Parsed(item.Item);
            place[RuleScopeNames.Index] = FormulaValue.FromNumber(item.Index);
        }

        if (facts.Get<AggregateListFact>() is { } list)
        {
            place[RuleScopeNames.Items] = FormulaValue.FromList(list.Items.Select(i => FormulaValue.FromMap(
            [
                new("label", FormulaValue.FromText(i.Label)),
                new("content", Parsed(i.Content)),
            ])));
        }

        return place;
    }

    /// <summary>A text as a value: its JSON value when it is JSON, else the text.</summary>
    private static FormulaValue Parsed(string text)
    {
        try
        {
            return FormulaValue.FromJson(text);
        }
        catch (FormatException)
        {
            return FormulaValue.FromText(text);
        }
    }
}

/// <summary>
/// FR-515: a computation as a stage handler. It evaluates the rule over its declared inputs, the place names and the run's
/// current scores (<see cref="OutcomesFact"/>: an outcome whose metric already has one is skipped), and returns
/// <c>Completed</c> with the output and outcomes, <c>Waiting</c> (<c>wait_when</c>: no output, no outcomes), or
/// <c>Failed</c>: <c>VALIDATION</c> with <c>fail_when</c>'s message, or the formula error's code. Counted per pack.
/// FR-620 (1.1.0): its <c>{ fetch: &lt;key&gt; }</c> inputs run first, in declared order, each with the computation's own
/// inputs; each output (parsed) becomes the input's value. A data source that fails fails the stage with its error, so one
/// stage fetches then computes (a follow-up that waits asks its source again next time).
/// </summary>
public sealed class ComputeStageHandler : IStageHandler
{
    private readonly ComputeRule _rule;
    private readonly string _packId;
    private readonly RuleStageHandlers? _rules;

    public ComputeStageHandler(ComputeRule rule, string packId)
        : this(rule, packId, null)
    {
    }

    internal ComputeStageHandler(ComputeRule rule, string packId, RuleStageHandlers? rules)
    {
        _rule = rule;
        _packId = packId;
        _rules = rules;
    }

    public ComputeRule Rule => _rule;

    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()?.Values ?? default;
        var fetched = await FetchInputsAsync(context, inputs, cancellationToken);
        if (fetched.Failed is { } failed)
        {
            return failed;
        }

        var scored = context.Facts.Get<OutcomesFact>()?.Scores.Select(s => s.Metric).ToHashSet(StringComparer.Ordinal);
        ComputeRuleResult result;
        try
        {
            result = ComputeRuleEvaluator.Evaluate(_rule, fetched.Inputs, RuleStageHandlers.PlaceOf(context.Facts), scored, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A permanent stage error, never a retried job: the same rule on the same inputs would fail again.
            return new StageHandlerResult(StageHandlerOutcome.Failed, $"{_rule.Key}: the computation couldn't be evaluated.")
            {
                ErrorCode = FormulaErrorCodes.Eval,
            };
        }

        RuleTelemetry.RecordCompute(_packId, result);
        return result.State switch
        {
            ComputeState.Completed => new StageHandlerResult(StageHandlerOutcome.Completed)
            {
                Output = result.Output,
                Outcomes = [.. result.Outcomes.Select(o => new OutcomeObservation(o.Metric, (double)o.Value))],
            },
            ComputeState.Waiting => new StageHandlerResult(StageHandlerOutcome.Waiting),
            _ => new StageHandlerResult(StageHandlerOutcome.Failed, result.Message) { ErrorCode = result.Error?.Code ?? EngineErrorCodes.Validation },
        };
    }

    /// <summary>FR-620: the inputs with each data source input's value filled in, or the stage failure of the first that
    /// fails (or can't be found: <c>DEFINITION_UNAVAILABLE</c>, the definition and pack disagree).</summary>
    private async Task<(JsonElement Inputs, StageHandlerResult? Failed)> FetchInputsAsync(StageHandlerContext context, JsonElement inputs, CancellationToken cancellationToken)
    {
        var sources = (_rule.Inputs?.Entries ?? []).Where(e => e.Kind == DeclaredInputKind.Fetch).ToList();
        if (sources.Count == 0)
        {
            return (inputs, null);
        }

        var values = inputs.ValueKind == JsonValueKind.Object ? JsonObject.Create(inputs) ?? [] : [];
        foreach (var source in sources)
        {
            if (_rules?.FindFetch(_packId, source.Rule ?? string.Empty) is not { } fetch)
            {
                return (inputs, new StageHandlerResult(StageHandlerOutcome.Failed, $"{_rule.Key}: the pack has no data source '{source.Rule}'.")
                {
                    ErrorCode = EngineErrorCodes.DefinitionUnavailable,
                });
            }

            var handler = new FetchStageHandler(fetch, _packId, _rules);
            var ran = await handler.RunAsync(context.RunId, inputs, RuleStageHandlers.PlaceOf(context.Facts), cancellationToken);
            if (ran.Outcome != StageHandlerOutcome.Completed)
            {
                return (inputs, ran with { Message = $"{_rule.Key} input '{source.Name}': {ran.Message}" });
            }

            values[source.Name] = ran.Output is null ? null : JsonNode.Parse(ran.Output);
        }

        using var document = JsonDocument.Parse(values.ToJsonString());
        return (document.RootElement.Clone(), null);
    }
}

/// <summary>
/// FR-618 (1.1.0, §4.129): a template rule as a stage handler. It fills in the template over its declared inputs and the
/// place names and completes with the document as the stage's output, or fails the stage with <c>RENDER_FAILED</c>.
/// Every artifact a render stage can write is Markdown, so a <c>format: text</c> document (whose values aren't escaped)
/// is stored made safe as Markdown (<see cref="RenderMarkdown.Safe"/>: no raw HTML, only https, http and mailto links).
/// Counted per pack.
/// </summary>
public sealed class RenderStageHandler(RenderRule rule, string packId) : IStageHandler
{
    public RenderRule Rule => rule;

    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()?.Values ?? default;
        RenderRuleResult result;
        try
        {
            result = RenderRuleEvaluator.Evaluate(rule, inputs, RuleStageHandlers.PlaceOf(context.Facts), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Failed, $"{rule.Key}: the document couldn't be built.")
            {
                ErrorCode = EngineErrorCodes.RenderFailed,
            });
        }

        RuleTelemetry.RecordRender(packId, result);
        return Task.FromResult(result.Completed
            ? new StageHandlerResult(StageHandlerOutcome.Completed) { Output = rule.Format == RenderFormat.Text ? RenderMarkdown.Safe(result.Output!) : result.Output }
            : new StageHandlerResult(StageHandlerOutcome.Failed, result.Message) { ErrorCode = EngineErrorCodes.RenderFailed });
    }
}

/// <summary>
/// FR-516, FR-517: a data source as a stage handler. It runs the requests (<see cref="DataSourceRunner"/>) with the pack's
/// secrets and completes with the shaped output, or fails the stage with <c>FETCH_NOT_FOUND</c>, <c>FETCH_UNAVAILABLE</c>
/// (or the official rule's own codes), <c>TOOL_CALL_BLOCKED</c>, <c>SECRET_REQUIRED</c> or a formula error. A fetch only
/// reads, so it needs no approval. Counted per pack and outcome.
/// </summary>
public sealed class FetchStageHandler : IStageHandler
{
    private readonly FetchRule _rule;
    private readonly string _packId;
    private readonly RuleStageHandlers _rules;

    internal FetchStageHandler(FetchRule rule, string packId, RuleStageHandlers rules)
    {
        _rule = rule;
        _packId = packId;
        _rules = rules;
    }

    public FetchRule Rule => _rule;

    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return RunAsync(context.RunId, context.Facts.Get<DeclaredInputsFact>()?.Values ?? default, RuleStageHandlers.PlaceOf(context.Facts), cancellationToken);
    }

    /// <summary>Runs the data source for run <paramref name="runId"/> over <paramref name="inputs"/> (its own stage's, or,
    /// FR-620, a computation's).</summary>
    internal async Task<StageHandlerResult> RunAsync(Guid runId, JsonElement inputs, IReadOnlyDictionary<string, FormulaValue> place, CancellationToken cancellationToken)
    {
        DataSourceResult result;
        try
        {
            var secrets = await _rules.SecretsAsync(_packId, runId, cancellationToken, _rule.Key);
            result = await _rules.DataSources.RunAsync(_rule, inputs, place, secrets, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A permanent stage error, never a retried job (no secret or URL in the message).
            return new StageHandlerResult(StageHandlerOutcome.Failed, $"Data source '{_rule.Key}' failed unexpectedly.")
            {
                ErrorCode = _rule.ErrorCodes?.Unavailable ?? EngineErrorCodes.FetchUnavailable,
            };
        }

        RuleTelemetry.RecordFetch(_packId, result);
        return result.Outcome == DataSourceOutcome.Completed
            ? new StageHandlerResult(StageHandlerOutcome.Completed) { Output = result.Output }
            : new StageHandlerResult(StageHandlerOutcome.Failed, result.Message) { ErrorCode = result.ErrorCode };
    }
}
