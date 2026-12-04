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
