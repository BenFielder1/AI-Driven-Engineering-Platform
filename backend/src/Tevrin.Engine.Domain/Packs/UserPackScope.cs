using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-464, FR-465: the names the official packs registered (pipeline ids, guards, handlers, tools). A user pack can't
/// shadow them; the user-pack rules use them to say a reference is an official one.
/// </summary>
public sealed record OfficialPackNames
{
    public static OfficialPackNames Empty { get; } = new();

    public IReadOnlyCollection<string> PipelineIds { get; init; } = [];

    public IReadOnlyCollection<string> Guards { get; init; } = [];

    public IReadOnlyCollection<string> Handlers { get; init; } = [];

    public IReadOnlyCollection<string> Tools { get; init; } = [];

    /// <summary>
    /// FR-622, FR-624 (1.1.0): the built-ins (guards and handlers) a project copy of an official pack may keep naming: that
    /// pack's own. Empty for every other user pack, which gets <c>DEF_USER_PACK_CODE</c> for any of them. The copy's
    /// origin's pipeline ids are left out of <see cref="PipelineIds"/>, as the copy keeps them (amending §4.105).
    /// </summary>
    public IReadOnlyCollection<string> KeptBuiltIns { get; init; } = [];

    /// <summary>
    /// FR-624 (1.1.0): the prompt context names a project copy keeps from its official pack (e.g. careers' <c>stage_id</c>,
    /// which its context provider fills for the pack's pipeline ids, which the copy keeps). Empty for every other user pack,
    /// whose prompts can't name them.
    /// </summary>
    public IReadOnlyCollection<string> KeptContexts { get; init; } = [];

    /// <summary>The official pack id a project copy was made from (FR-624), or <c>null</c> for every other user pack.</summary>
    public string? CopyOf { get; init; }

    /// <summary>
    /// FR-624 (1.1.0): the data sources a project copy keeps from its official pack, by key, each with its definition's
    /// fingerprint (<see cref="FingerprintOf"/>). A copy's data source with that key and an unchanged definition is the
    /// official one: it may use the official-only fields (a <c>secret()</c> base, <c>error_codes</c>, FR-517) and runs with
    /// the operator's secrets, as the official pack's does. Once edited it is a user pack's data source like any other.
    /// Empty for every other user pack.
    /// </summary>
    public IReadOnlyDictionary<string, string> KeptDataSources { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Whether a rule is one of <see cref="KeptDataSources"/>, unchanged.</summary>
    public bool KeepsDataSource(string key, UserPackRuleType type, string definition) =>
        type == UserPackRuleType.Fetch && KeptDataSources.TryGetValue(key, out var kept)
        && string.Equals(kept, FingerprintOf(definition), StringComparison.Ordinal);

    /// <summary>The rule origin a rule of this pack is read with: official for a kept data source, else user.</summary>
    public Rules.RuleOrigin OriginOf(string key, UserPackRuleType type, string definition) =>
        KeepsDataSource(key, type, definition) ? Rules.RuleOrigin.Official : Rules.RuleOrigin.User;

    /// <summary>A data source definition's fingerprint, in its stored form (<see cref="Rules.RuleDefinitionForm"/>), by
    /// <see cref="RuleFingerprint"/>: key order, spacing and how a number or a string is spelt don't matter, so a
    /// definition read back from <c>jsonb</c> keeps it.</summary>
    public static string FingerprintOf(string definition) =>
        RuleFingerprint.Of(Rules.RuleDefinitionForm.Normalise(UserPackRuleType.Fetch, definition));

    /// <summary>The names of an official <paramref name="catalog"/> (the merged catalog of the registered packs) and the
    /// ids of their <paramref name="pipelineIds"/>.</summary>
    public static OfficialPackNames From(PackCatalog catalog, IEnumerable<string> pipelineIds)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(pipelineIds);
        return new OfficialPackNames
        {
            PipelineIds = [.. pipelineIds],
            Guards = catalog.Guards,
            Handlers = catalog.Handlers,
            Tools = catalog.Tools,
        };
    }
}

/// <summary>
/// FR-465, §4.105: what a user pack's pipeline may refer to: the pack's own agents, artefact templates, tools and rules,
/// the id the pipeline must have (<see cref="PackKeys.PipelineId"/>), and the official names it may not take.
/// </summary>
public sealed record UserPackScope
{
    /// <summary>The id the definition's <c>pipeline:</c> must equal: the key in the builder, <c>&lt;slug&gt;.&lt;key&gt;</c>
    /// once published.</summary>
    public required string PipelineId { get; init; }

    public IReadOnlyCollection<string> Agents { get; init; } = [];

    public IReadOnlyCollection<string> ArtifactTemplates { get; init; } = [];

    public IReadOnlyCollection<string> Tools { get; init; } = [];

    /// <summary>FR-453: the tools each of the pack's agents may call (its component's <c>tools</c>), by agent key. A stage may
    /// offer an agent only these.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> AgentTools { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>FR-513 (PR 4): the pack's rule keys (for <c>rule:</c>, <c>compute:</c> and <c>fetch:</c>).</summary>
    public IReadOnlyCollection<string> Rules { get; init; } = [];

    public OfficialPackNames Official { get; init; } = OfficialPackNames.Empty;

    /// <summary>The scope of pipeline <paramref name="pipelineKey"/> of <paramref name="content"/>; <paramref name="slug"/>
    /// is the pack's slug once published (<c>null</c> in the builder).</summary>
    public static UserPackScope For(UserPackContent content, string pipelineKey, string? slug, OfficialPackNames official)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(official);
        return new UserPackScope
        {
            PipelineId = PackKeys.PipelineId(slug, pipelineKey),
            Agents = [.. content.Agents.Select(a => a.Key)],
            ArtifactTemplates = [.. content.Artifacts.Select(a => a.Key)],
            Tools = [.. content.Tools.Select(t => t.Key)],
            AgentTools = content.Agents.ToDictionary(a => a.Key, a => a.Tools, StringComparer.Ordinal),
            Rules = [.. content.Rules.Select(r => r.Key)],
            Official = official,
        };
    }
}
