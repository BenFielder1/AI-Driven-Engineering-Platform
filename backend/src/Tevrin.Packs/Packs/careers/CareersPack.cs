using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>
/// FR-378: the job applications pack. It registers <c>Definitions/job-application.pipeline.yaml</c> and
/// <c>Definitions/job-digest.pipeline.yaml</c>, the JSON artifacts' schemas, the agents' prompt templates, the fact-checker
/// bindings' job types, the <c>stage_id</c> context name (FR-385) and its rule files. FR-621 (1.1.0): every guard and
/// handler is a rule now, so it registers no guards or handlers; the 0.9.0 names (<c>careers.track</c>, …) are aliases of
/// the rules (<see cref="CareersRules.Aliases"/>), so runs pinned to 0.9.0 or 1.0.0 definitions still resolve. FR-388: it
/// registers no tools, and nothing leaves Tevrin. It references only the engine (D-0.7.0-23). Both pipelines are
/// engine-controlled (the default <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class CareersPack : EmbeddedPack
{
    /// <summary>The pack id (D-0.9.0-5): the namespace of its guard and handler names (<c>careers.track</c>).</summary>
    public const string PackId = "careers";

    /// <summary>FR-380: the pipeline id of <c>job-application.pipeline.yaml</c>.</summary>
    public const string ApplicationPipelineId = "job-application";

    /// <summary>FR-390: the pipeline id of <c>job-digest.pipeline.yaml</c>.</summary>
    public const string DigestPipelineId = "job-digest";

    public const string ApplicationDefinitionName = "job-application.pipeline.yaml";

    public const string DigestDefinitionName = "job-digest.pipeline.yaml";

    /// <summary>The definitions' embedded resource (and source) names.</summary>
    public static IReadOnlyList<string> DefinitionNames { get; } = [ApplicationDefinitionName, DigestDefinitionName];

    public override string Id => PackId;

    protected override IEnumerable<string> Definitions => DefinitionNames;

    protected override IEnumerable<string> Schemas => CareersArtifacts.Json.Select(CareersArtifacts.SchemaOf);

    protected override IEnumerable<string> Prompts => CareersPrompts.All;

    protected override IEnumerable<string> ContextNames => [CareersPrompts.StageIdContext];

    protected override IEnumerable<string> JobTypes => CareersJobTypes.All;

    /// <summary>FR-518 (1.0.0): the rules that replaced the converted guards and handlers.</summary>
    protected override IEnumerable<string> Rules => CareersRules.All;

    /// <summary>FR-519 (1.0.0): each converted 0.9.0 name and its rule, so runs pinned to 0.9.0 keep working.</summary>
    protected override IEnumerable<KeyValuePair<string, string>> Aliases => CareersRules.Aliases;

    /// <summary>An embedded definition, by its name (e.g. <see cref="ApplicationDefinitionName"/>).</summary>
    public static Stream OpenDefinition(string name) => OpenPackResource(typeof(CareersPack).Assembly, PackId, DefinitionsFolder + name);

    /// <summary>The text (UTF-8) of a resource in the pack's folder (e.g. <c>Definitions/&lt;file&gt;</c>).</summary>
    public static string ReadText(string resource) => ReadPackResource(typeof(CareersPack).Assembly, PackId, resource);
}
