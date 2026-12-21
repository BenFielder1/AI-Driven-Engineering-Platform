using System.Text.Json;
using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Engine.Domain.Pipelines;

// FR-278: the extension points a pack implements or registers through. They live in the engine domain because a pack
// references only Tevrin.Engine.Domain (D-0.7.0-23). They're deliberately small: M58 (state machine, cascade) and M59
// (stage execution, agent context and tools) flesh out the contexts they receive, additively.

/// <summary>
/// FR-278: a pipeline pack. <see cref="Register"/> is called once when the runtime builds its pipeline registry, and
/// names everything the pack provides. Implementations of guards, handlers and tools are bound by name in the host's DI
/// (<c>AddPipelineGuard&lt;T&gt;("pack.name")</c> and so on), because a pack doesn't reference DI.
/// </summary>
public interface IPipelinePack
{
    /// <summary>The pack id (kebab-case, e.g. <c>sdlc</c>); every guard, handler and tool name the pack registers starts
    /// with <c>&lt;Id&gt;.</c>.</summary>
    string Id { get; }

    void Register(IPackRegistry registry);

    /// <summary>
    /// FR-330 (0.8.0): who starts and moves runs of the pack's pipeline <paramref name="pipelineId"/>:
    /// <see cref="RunControl.Engine"/> (the default) or <see cref="RunControl.Host"/>. The engine's run-control endpoints
    /// refuse a host-controlled pipeline (<c>RUN_CONTROLLED_BY_HOST</c>). Declared in code, not in the definition, so the
    /// definition and its hash don't change.
    /// </summary>
    RunControl RunControlOf(string pipelineId) => RunControl.Engine;
}

/// <summary>FR-330: who starts and moves a pipeline's runs.</summary>
public enum RunControl
{
    /// <summary>The engine: its run-control endpoints and the run driver (FR-331–FR-337).</summary>
    Engine = 0,

    /// <summary>The host's own pages and endpoints (the SDLC); the engine only records and shows the run.</summary>
    Host = 1,
}

/// <summary>
/// FR-278: what a pack registers. Guard, handler and tool names are namespaced by the pack id
/// (<c>sdlc.working-copy-prepared</c>); job type, setting and artifact names aren't (job types keep their stored values).
/// A malformed or wrongly namespaced name throws <see cref="ArgumentException"/>: it's a programming error.
/// </summary>
public interface IPackRegistry
{
    /// <summary>The id of the pack being registered.</summary>
    string PackId { get; }

    /// <summary>A pipeline definition (YAML text), e.g. an embedded <c>sdlc.pipeline.yaml</c>; <paramref name="name"/>
    /// names it in errors.</summary>
    void AddDefinition(string name, string yaml);

    /// <summary>A pipeline definition read from <paramref name="yaml"/> (UTF-8), e.g. an embedded resource stream.</summary>
    void AddDefinition(string name, Stream yaml);

    /// <summary>A JSON Schema file an artifact's <c>schema</c> can name (e.g. <c>plan.schema.json</c>).</summary>
    void AddSchema(string name, string json);

    /// <summary>A prompt template an agent stage's <c>prompt</c> can name.</summary>
    void AddPrompt(string name, string promptTemplate);

    /// <summary>FR-295: a context section name the pack's <see cref="IAgentContextProvider"/>s supply (e.g.
    /// <c>codebase_summary</c>), so a prompt may require its placeholder.</summary>
    void AddContextName(string name);

    /// <summary>An <see cref="IGuard"/> name (<c>&lt;pack&gt;.&lt;name&gt;</c>).</summary>
    void AddGuard(string name);

    /// <summary>An <see cref="IStageHandler"/> name (<c>&lt;pack&gt;.&lt;name&gt;</c>), not external.</summary>
    void AddStageHandler(string name) => AddStageHandler(name, external: false);

    /// <summary>
    /// An <see cref="IStageHandler"/> name (<c>&lt;pack&gt;.&lt;name&gt;</c>). FR-360 (0.8.0): <paramref name="external"/>
    /// marks a handler that sends, publishes, submits or pays outside Tevrin; it runs only after an approved
    /// <c>external_action</c> gate. Declared in code, so no definition or hash changes.
    /// </summary>
    void AddStageHandler(string name, bool external);

    /// <summary>An <see cref="IAgentTool"/> name (<c>&lt;pack&gt;.&lt;name&gt;</c>) registered without a tier: it gets
    /// <see cref="ToolTierRules.DefaultRegisteredTier"/> (<c>write</c>) and isn't external.</summary>
    void AddTool(string name) => AddTool(name, ToolTierRules.DefaultRegisteredTier, external: false);

    /// <summary>
    /// An <see cref="IAgentTool"/> name (<c>&lt;pack&gt;.&lt;name&gt;</c>) with its FR-358 <paramref name="tier"/> (0.8.0);
    /// FR-360: <paramref name="external"/> marks a tool that acts outside Tevrin (it runs only after an approved
    /// <c>external_action</c> gate). Declared in code, so no definition or hash changes.
    /// </summary>
    void AddTool(string name, ToolTier tier, bool external = false);

    /// <summary>A job type the pack handles (its job handler is registered in the host's DI).</summary>
    void AddJobType(string jobType);

    /// <summary>A run setting the pack's <see cref="IRunSettingsProvider"/> supplies (e.g. <c>review_cycles</c>).</summary>
    void AddSetting(string name);

    /// <summary>An artifact key a pack handler produces outside any stage (e.g. an import job's output), so a definition
    /// may read it without a producing stage (<see cref="DefinitionErrorCodes.ArtifactNoProducer"/>).</summary>
    void AddArtifactProducer(string artifactKey);

    /// <summary>FR-513 (1.0.0): a rule file (<c>&lt;key&gt;.rule.yaml</c>, YAML text) whose rule the pack's definitions
    /// may name with <c>{ rule: &lt;key&gt; }</c>; <paramref name="name"/> names it in errors.</summary>
    void AddRule(string name, string yaml);

    /// <summary>
    /// FR-519 (1.0.0): an alias from a guard or handler name the pack registered in an earlier version
    /// (<c>&lt;pack&gt;.&lt;name&gt;</c>) to the rule <paramref name="rule"/> (a key of a rule file it registers) that
    /// replaced it. A run pinned to a definition that names the old name runs the rule there (<see cref="RuleAliases"/>),
    /// with the inputs the rule declares, and the rule's findings are attributed to the old name.
    /// </summary>
    void AddAlias(string name, string rule);

    /// <summary>
    /// FR-623 (1.1.0): a pack's files in the 1.0.0 import format (<c>tevrin-pack.yaml</c>, <c>agents/&lt;key&gt;.md</c>,
    /// <c>artifacts/&lt;key&gt;.schema.json</c>, <c>rules/&lt;key&gt;.rule.yaml</c>, <c>pipelines/&lt;key&gt;.pipeline.yaml</c>),
    /// read by the same reader as a user pack's import. Each pipeline is a definition (<c>&lt;key&gt;.pipeline.yaml</c>,
    /// in the order given), each schema a schema (<c>&lt;key&gt;.schema.json</c>), each agent a prompt template named
    /// <c>&lt;pack&gt;.&lt;key&gt;</c>, and each rule file a rule. A file the reader has a problem with is a programming
    /// error. What the files can't grant (guards, handlers, job types, context names, aliases) the pack registers in code.
    /// </summary>
    void AddPackFiles(IReadOnlyList<PackFileText> files);
}

/// <summary>FR-623 (1.1.0): one file of a pack folder, by its path in the import format (e.g. <c>agents/scout.md</c>), as
/// UTF-8 text.</summary>
public sealed record PackFileText(string Path, string Text);

/// <summary>FR-282: what a guard is evaluated against. <see cref="Facts"/> carries anything else (M58/M59 add facts).</summary>
public sealed record GuardContext(Guid RunId, Guid ProjectId, string StageId, ApprovalMode ApprovalMode, FactBag Facts);

/// <summary>A guard's verdict: <see cref="Ok"/>, or the reasons it failed (the user-facing messages, in order).</summary>
public sealed record GuardResult(bool Ok, IReadOnlyList<string> Reasons)
{
    public static GuardResult Pass { get; } = new(true, []);

    public static GuardResult Fail(params string[] reasons) => new(false, reasons);
}

/// <summary>FR-282: a named check, used in <c>requires:</c> (before entering a stage) and <c>validate:</c> (on a stage's
/// output, which arrives as a <see cref="StageOutputFact"/>).</summary>
public interface IGuard
{
    Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken);
}

/// <summary>The output a <c>validate:</c> guard checks.</summary>
public sealed record StageOutputFact(string ArtifactKey, ArtifactFormat Format, string Content);

/// <summary>
/// D-0.7.0-44: the agent attempt whose output a <c>validate:</c> guard checks, next to its <see cref="StageOutputFact"/>:
/// the attempt number (1 = first), the reply as the provider sent it (before the engine trims it into the output), and the
/// request's opaque host state, so a pack's guard can apply the check of that attempt (e.g. a corrective re-run checked
/// less strictly than the first). Absent outside an agent stage's validation.
/// </summary>
public sealed record StageAttemptFact(int Attempt, string Reply, object? HostState);

/// <summary>
/// An immutable bag of typed facts, keyed by type: one value per fact type. Extensible without changing the contexts
/// that carry it.
/// </summary>
public sealed class FactBag
{
    private readonly Dictionary<Type, object> _facts;

    private FactBag(Dictionary<Type, object> facts) => _facts = facts;

    public static FactBag Empty { get; } = new([]);

    /// <summary>A copy with <paramref name="fact"/> added (replacing any fact of the same type).</summary>
    public FactBag With<T>(T fact)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(fact);
        return new FactBag(new Dictionary<Type, object>(_facts) { [typeof(T)] = fact });
    }

    public T? Get<T>()
        where T : class =>
        _facts.TryGetValue(typeof(T), out var fact) ? (T)fact : null;

    public bool TryGet<T>(out T fact)
        where T : class
    {
        fact = Get<T>()!;
        return fact is not null;
    }
}

/// <summary>
/// What a code stage's handler runs with: the run, its project, the stage that declares the handler in the run's pinned
/// definition, and <see cref="Facts"/> from the host (e.g. the job the work runs in, as the runtime's <c>StageJobFact</c>).
/// </summary>
public sealed record StageHandlerContext(Guid RunId, Guid ProjectId, string StageId, FactBag Facts);

public enum StageHandlerOutcome
{
    /// <summary>The stage's work is done.</summary>
    Completed = 0,

    /// <summary>The work continues elsewhere (e.g. a job was enqueued); the stage stays current.</summary>
    Waiting = 1,

    Failed = 2,
}

public sealed record StageHandlerResult(StageHandlerOutcome Outcome, string? Message = null)
{
    /// <summary>D-0.7.0-43: a <see cref="StageHandlerOutcome.Failed"/> result's error code (the job fails with it);
    /// <c>null</c> means <c>VALIDATION</c>.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>FR-355: a completed map item or reduce handler's output, stored as a version of the map stage's
    /// <c>output</c> (an item's with its index). D-0.9.0-13: a top-level handler stage's output, stored as a version of the
    /// stage's <c>output</c> (schema-checked, as an agent's). <c>null</c>, or a stage with no <c>output</c>, stores nothing.</summary>
    public string? Output { get; init; }

    /// <summary>FR-395 (0.9.0): declared outcomes the handler observed, each recorded on the run as a user's declared record
    /// is (FR-374, §4.86), with source <c>stage:&lt;stageId&gt;</c>. Recorded when the handler completes, and by a
    /// follow-up check that answers <see cref="StageHandlerOutcome.Waiting"/> too (a repeating check records each outcome as
    /// it is reached); never for <see cref="StageHandlerOutcome.Failed"/>.</summary>
    public IReadOnlyList<OutcomeObservation> Outcomes { get; init; } = [];
}

/// <summary>FR-395 (0.9.0): one declared outcome a handler observed, <c>{ metric, value, observedAt?, note? }</c>
/// (<see cref="ObservedAt"/> defaults to the time the engine records it).</summary>
public sealed record OutcomeObservation(string Metric, double Value)
{
    public DateTimeOffset? ObservedAt { get; init; }

    public string? Note { get; init; }
}

/// <summary>FR-395, §4.86 (0.9.0): one current (not superseded) declared score of the run: the metric, the fan-out
/// branch (<c>null</c> outside a fan-out target), the recorded value and the score.</summary>
public sealed record CurrentOutcome(string Metric, string? Branch, double Value, double Score);

/// <summary>FR-395, §4.86 (0.9.0): the fact every handler stage (main flow and follow-up) gets: the run's current declared
/// scores, so a repeating handler can skip metrics it has already recorded.</summary>
public sealed record OutcomesFact(IReadOnlyList<CurrentOutcome> Scores)
{
    /// <summary>Whether the run has a current score for <paramref name="metric"/> (any branch).</summary>
    public bool Has(string metric) => Scores.Any(s => string.Equals(s.Metric, metric, StringComparison.Ordinal));
}

/// <summary>FR-280: the work of a code stage (<c>handler: &lt;pack&gt;.&lt;name&gt;</c>).</summary>
public interface IStageHandler
{
    Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken);
}

/// <summary>
/// FR-360 (0.8.0): exactly what an external handler will send (<see cref="Content"/>, e.g. a JSON body), as prepared before
/// anything is sent. It is shown on the <c>external_action</c> gate and, once approved, handed back to
/// <see cref="IExternalStageHandler.SendAsync"/> unchanged. It must not carry credentials (D-0.8.0-31).
/// </summary>
public sealed record ExternalActionPayload(string Content);

/// <summary>
/// FR-360 (0.8.0): the work of a code stage whose handler is registered <c>external: true</c> (it sends, publishes, submits
/// or pays outside Tevrin). The engine never calls <see cref="IStageHandler.ExecuteAsync"/> on it. It first calls
/// <see cref="PreparePayloadAsync"/>, which must not act outside Tevrin, and raises an <c>external_action</c> gate showing
/// that payload. After an Owner approves it, the engine calls <see cref="SendAsync"/> once with the approved payload, which
/// the handler sends as given (recomputing it would send something nobody approved). Credentials come from the
/// handler's own configuration at send time.
/// </summary>
public interface IExternalStageHandler : IStageHandler
{
    /// <summary>What the handler would send for this stage, with no effect outside Tevrin.</summary>
    Task<ExternalActionPayload> PreparePayloadAsync(StageHandlerContext context, CancellationToken cancellationToken);

    /// <summary>Sends <paramref name="approved"/>, the payload an Owner approved, exactly as given.</summary>
    Task<StageHandlerResult> SendAsync(StageHandlerContext context, ExternalActionPayload approved, CancellationToken cancellationToken);

    /// <summary>Never used for an external handler: it runs only through its approved gate.</summary>
    Task<StageHandlerResult> IStageHandler.ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken) =>
        Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Failed, "An external handler runs only after its external_action gate is approved.")
        {
            ErrorCode = Common.EngineErrorCodes.DefinitionUnavailable,
        });
}

/// <summary>A tool's description for the model: name, what it does, and its arguments as a JSON Schema object.</summary>
public sealed record ToolSpec(string Name, string Description, JsonElement InputSchema);

/// <summary>A tool call's result: text for the model, and whether the call failed.</summary>
public sealed record ToolResult(string Content, bool IsError = false)
{
    /// <summary>FR-456 (1.0.0): an HTTP tool's call as recorded on the agent run (redacted); <c>null</c> for other tools.</summary>
    public Packs.HttpToolCallDetail? Http { get; init; }
}

/// <summary>FR-280: a tool an agent stage lists in <c>agent.tools</c>. Bad arguments are an error result, not an
/// exception.</summary>
public interface IAgentTool
{
    ToolSpec Spec { get; }

    Task<ToolResult> InvokeAsync(JsonElement args, CancellationToken cancellationToken);
}

/// <summary>What an agent's context is being built for.</summary>
public sealed record AgentContextRequest(Guid RunId, Guid ProjectId, string PipelineId, string StageId, string AgentKey)
{
    /// <summary>
    /// The placeholders the host already supplies (its prompt values win over context): a provider may skip reading
    /// sections that only fill these.
    /// </summary>
    public IReadOnlySet<string> SuppliedPlaceholders { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>FR-345, §4.65: the fan-out branch (variant label) the context is for; <c>null</c> outside a fan-out. A
    /// provider must not return a sibling branch's output.</summary>
    public string? Branch { get; init; }
}

/// <summary>One named block of context for the prompt.</summary>
public sealed record AgentContextSection(string Name, string Content);

/// <summary>FR-278: adds pack context (e.g. the SDLC's codebase summary) to an agent stage's prompt.</summary>
public interface IAgentContextProvider
{
    /// <summary>The pipeline the provider serves.</summary>
    string PipelineId { get; }

    Task<IReadOnlyList<AgentContextSection>> GetContextAsync(AgentContextRequest request, CancellationToken cancellationToken);
}

/// <summary>An approval that invalidated artifacts (§4.54).</summary>
public sealed record InvalidationContext(Guid RunId, Guid ProjectId, string ApprovedArtifactKey, IReadOnlyList<string> InvalidatedArtifactKeys);

/// <summary>FR-278, FR-289, §4.54: pack effects of an invalidation (the SDLC resets steps).</summary>
public interface IInvalidationHook
{
    string PipelineId { get; }

    /// <summary>
    /// Pure, for <see cref="DefinitionCascade.Effect"/>: the stages the pack's own effect of approving
    /// <paramref name="approvedArtifactKey"/> counts as produced in, so they're considered for the fallback stage (the
    /// SDLC's step reset counts as produced in <c>execution</c>). Called only when the artifact's cascade isn't
    /// <see cref="CascadeMode.None"/>; empty when the pack has no effect.
    /// </summary>
    IReadOnlyList<string> FallbackStages(string approvedArtifactKey, IReadOnlyList<string> invalidatedArtifactKeys);

    Task OnInvalidatedAsync(InvalidationContext context, CancellationToken cancellationToken);
}

/// <summary>FR-278: the per-project values of a pipeline's <c>settings</c> (e.g. <c>review_cycles</c>).</summary>
public interface IRunSettingsProvider
{
    string PipelineId { get; }

    /// <summary>Setting <paramref name="name"/> for <paramref name="projectId"/>, or <c>null</c> when not provided.</summary>
    Task<int?> GetSettingAsync(Guid projectId, string name, CancellationToken cancellationToken);
}

/// <summary>What a new run's start stage is chosen for.</summary>
public sealed record RunStartContext(Guid ProjectId, string PipelineId, IReadOnlyList<string> StartStages, FactBag Facts);

/// <summary>§4.49: picks a new run's start stage among the definition's <c>start</c> (default: the first).</summary>
public interface IRunStartSelector
{
    string PipelineId { get; }

    /// <summary>One of <see cref="RunStartContext.StartStages"/>.</summary>
    Task<string> SelectStartAsync(RunStartContext context, CancellationToken cancellationToken);
}
