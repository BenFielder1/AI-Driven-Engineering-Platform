using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Markets;

/// <summary>
/// FR-418: the market research desk pack. It registers <c>market-research</c>, the JSON artifacts' schemas, the agents'
/// prompt templates, the risk manager's job type, the context names the host fills (<c>side</c>, <c>grades</c>), its
/// guard and handler names, and (1.0.0, FR-518, FR-519) its rule files and the aliases from the converted 0.9.0 names. It registers no tools, and no handler is external: decisions are paper records and nothing
/// is traded (FR-425, D-0.9.0-18). It references only the engine (D-0.7.0-23) and makes no network calls: the host
/// implements <see cref="IPriceHistorySource"/>. The pipeline is engine-controlled (the default
/// <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class MarketsPack : EmbeddedPack
{
    /// <summary>The pack id (D-0.9.0-23): the namespace of its guard and handler names.</summary>
    public const string PackId = "markets";

    /// <summary>FR-421, D-0.9.0-23: the pipeline id of <c>market-research.pipeline.yaml</c>.</summary>
    public const string PipelineId = "market-research";

    public const string DefinitionName = "market-research.pipeline.yaml";

    public override string Id => PackId;

    protected override IEnumerable<string> Definitions => [DefinitionName];

    protected override IEnumerable<string> Schemas => MarketsArtifacts.Json.Select(MarketsArtifacts.SchemaOf);

    protected override IEnumerable<string> Prompts => MarketsPrompts.All;

    protected override IEnumerable<string> ContextNames => MarketsPrompts.ContextNames;

    protected override IEnumerable<string> JobTypes => MarketsJobTypes.All;

    protected override IEnumerable<string> Guards => MarketsGuardNames.All;

    protected override IEnumerable<string> Handlers => MarketsHandlerNames.All;

    /// <summary>FR-518 (1.0.0): the rules that replaced the converted guard and handler.</summary>
    protected override IEnumerable<string> Rules => MarketsRules.All;

    /// <summary>FR-519 (1.0.0): each converted 0.9.0 name and its rule, so runs pinned to 0.9.0 keep working.</summary>
    protected override IEnumerable<KeyValuePair<string, string>> Aliases => MarketsRules.Aliases;

    /// <summary>An embedded definition, by its name (<see cref="DefinitionName"/>).</summary>
    public static Stream OpenDefinition(string name) => OpenPackResource(typeof(MarketsPack).Assembly, PackId, DefinitionsFolder + name);

    /// <summary>The text (UTF-8) of a resource in the pack's folder (e.g. <c>Definitions/&lt;file&gt;</c>).</summary>
    public static string ReadText(string resource) => ReadPackResource(typeof(MarketsPack).Assembly, PackId, resource);
}
