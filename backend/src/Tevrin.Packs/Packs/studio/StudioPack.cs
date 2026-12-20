using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-398: the content studio pack. It registers <c>Definitions/content-studio.pipeline.yaml</c>, the JSON artifacts'
/// schemas, the agents' prompt templates, the fact-checker binding's job type and its rule files. FR-621 (1.1.0): its guards
/// and its render handler are rules now, so it registers no guards or handlers; the 0.9.0 names (<c>studio.render</c>, …)
/// are aliases of the rules (<see cref="StudioRules.Aliases"/>), so runs pinned to 0.9.0 or 1.0.0 definitions still
/// resolve. FR-405: it registers no tools, so nothing is published or fetched (D-0.9.0-17). It references only the engine
/// (D-0.7.0-23). The pipeline is engine-controlled (the default <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class StudioPack : EmbeddedPack
{
    /// <summary>The pack id (D-0.9.0-23): the namespace of its guard and handler names (<c>studio.render</c>).</summary>
    public const string PackId = "studio";

    /// <summary>FR-400, D-0.9.0-23: the pipeline id of <c>content-studio.pipeline.yaml</c>.</summary>
    public const string PipelineId = "content-studio";

    public const string DefinitionName = "content-studio.pipeline.yaml";

    public override string Id => PackId;

    protected override IEnumerable<string> Definitions => [DefinitionName];

    protected override IEnumerable<string> Schemas => StudioArtifacts.Json.Select(StudioArtifacts.SchemaOf);

    protected override IEnumerable<string> Prompts => StudioPrompts.All;

    protected override IEnumerable<string> JobTypes => StudioJobTypes.All;

    /// <summary>FR-518 (1.0.0): the rules that replaced the converted guards.</summary>
    protected override IEnumerable<string> Rules => StudioRules.All;

    /// <summary>FR-519 (1.0.0): each converted 0.9.0 name and its rule, so runs pinned to 0.9.0 keep working.</summary>
    protected override IEnumerable<KeyValuePair<string, string>> Aliases => StudioRules.Aliases;

    /// <summary>An embedded definition, by its name (<see cref="DefinitionName"/>).</summary>
    public static Stream OpenDefinition(string name) => OpenPackResource(typeof(StudioPack).Assembly, PackId, DefinitionsFolder + name);

    /// <summary>The text (UTF-8) of a resource in the pack's folder (e.g. <c>Definitions/&lt;file&gt;</c>).</summary>
    public static string ReadText(string resource) => ReadPackResource(typeof(StudioPack).Assembly, PackId, resource);
}
