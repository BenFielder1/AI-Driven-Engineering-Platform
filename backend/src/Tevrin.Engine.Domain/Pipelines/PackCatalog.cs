using Tevrin.Engine.Domain.Jobs;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-276, FR-278: what the registered packs (and the host's DI registrations) provide, as names, so the validator can
/// check a definition's references without loading anything. Guards, handlers, tools and job types are global (names are
/// namespaced by pack id); <see cref="Schemas"/> and <see cref="Settings"/> are the defining pack's own. The engine's job
/// types (<see cref="EngineJobTypes"/>) are always known.
/// </summary>
public sealed record PackCatalog
{
    public static PackCatalog Empty { get; } = new();

    public IReadOnlyCollection<string> Guards { get; init; } = [];

    public IReadOnlyCollection<string> Handlers { get; init; } = [];

    public IReadOnlyCollection<string> Tools { get; init; } = [];

    /// <summary>FR-358 (0.8.0): each tool's registered tier; a tool missing here is
    /// <see cref="ToolTierRules.DefaultRegisteredTier"/> (<see cref="ToolTierRules.TierOf"/>).</summary>
    public IReadOnlyDictionary<string, ToolTier> ToolTiers { get; init; } = new Dictionary<string, ToolTier>(StringComparer.Ordinal);

    /// <summary>FR-360 (0.8.0): the tools a pack registered <c>external: true</c> (each call waits on an
    /// <c>external_action</c> gate).</summary>
    public IReadOnlyCollection<string> ExternalTools { get; init; } = [];

    /// <summary>Pack job types (registered handlers); <see cref="EngineJobTypes.All"/> are added implicitly.</summary>
    public IReadOnlyCollection<string> JobTypes { get; init; } = [];

    /// <summary>Settings the pack's <see cref="IRunSettingsProvider"/> supplies.</summary>
    public IReadOnlyCollection<string> Settings { get; init; } = [];

    /// <summary>JSON Schema files the pack embeds, by name (e.g. <c>plan.schema.json</c>).</summary>
    public IReadOnlyCollection<string> Schemas { get; init; } = [];

    /// <summary>Embedded schemas that aren't valid JSON Schema: name → reason (checked by the runtime).</summary>
    public IReadOnlyDictionary<string, string> InvalidSchemas { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>FR-295, D-0.7.0-33: the defining pack's prompts (name → template), checked against every agent stage's
    /// prompt (<c>DEF_UNKNOWN_PROMPT</c>); <c>null</c> when the pack registers no prompts (its prompts live in the host),
    /// so the check is skipped.</summary>
    public IReadOnlyDictionary<string, string>? Prompts { get; init; }

    /// <summary>FR-295: the context section names the pack's <see cref="IAgentContextProvider"/>s supply, which a prompt's
    /// required placeholders may use.</summary>
    public IReadOnlyCollection<string> ContextNames { get; init; } = [];

    /// <summary>Artifact keys a pack handler (not a stage) produces, e.g. an import job's output.</summary>
    public IReadOnlyCollection<string> ProducedArtifacts { get; init; } = [];

    /// <summary>FR-513 (1.0.0): the defining pack's rules by key, which <c>{ rule: &lt;key&gt; }</c> may name (their type
    /// and declared inputs are checked where they are named, <c>DEF_RULE_INPUT</c>).</summary>
    public IReadOnlyDictionary<string, Rules.RuleDefinition> Rules { get; init; } = new Dictionary<string, Rules.RuleDefinition>(StringComparer.Ordinal);

    /// <summary>FR-513: the pack's rules that don't parse: key → reason (naming one is <c>DEF_RULE_INPUT</c>).</summary>
    public IReadOnlyDictionary<string, string> InvalidRules { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The code of a <c>{ rule: &lt;key&gt; }</c> naming no rule of the pack: <c>DEF_RULE_INPUT</c>, and
    /// <c>DEF_USER_PACK_REFERENCE</c> in a user pack (§4.105: a user pack names only its own rules).</summary>
    public string UnknownRuleCode { get; init; } = DefinitionErrorCodes.RuleInput;

    public bool HasJobType(string jobType) =>
        EngineJobTypes.All.Contains(jobType, StringComparer.Ordinal) || JobTypes.Contains(jobType, StringComparer.Ordinal);
}
