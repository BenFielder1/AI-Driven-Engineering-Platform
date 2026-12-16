using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Coach;

/// <summary>
/// FR-338, FR-339: the Impulse coaching pack. It registers <c>Definitions/impulse-coach.pipeline.yaml</c>, the artifacts'
/// JSON schemas, the agents' prompt templates and the Velocity guard name (FR-340). It references only the engine
/// (D-0.7.0-23); the host binds <see cref="VelocityLoadRulesGuard"/> to <see cref="CoachGuardNames.VelocityLoadRules"/>.
/// The pipeline is engine-controlled (the default <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class CoachPack : EmbeddedPack
{
    /// <summary>The pack id: the namespace of its guard names (<c>coach.velocity-load-rules</c>).</summary>
    public const string PackId = "coach";

    /// <summary>The pipeline id of <c>impulse-coach.pipeline.yaml</c>.</summary>
    public const string PipelineId = "impulse-coach";

    /// <summary>The definition's embedded resource (and source) name.</summary>
    public const string DefinitionName = "impulse-coach.pipeline.yaml";

    public override string Id => PackId;

    protected override IEnumerable<string> Definitions => [DefinitionName];

    protected override IEnumerable<string> Schemas => CoachArtifacts.All.Select(CoachArtifacts.SchemaOf);

    protected override IEnumerable<string> Prompts => CoachPrompts.All;

    protected override IEnumerable<string> Guards => CoachGuardNames.All;

    /// <summary>The embedded <c>impulse-coach.pipeline.yaml</c>.</summary>
    public static Stream OpenDefinition() => OpenPackResource(typeof(CoachPack).Assembly, PackId, DefinitionsFolder + DefinitionName);

    /// <summary>The text (UTF-8) of a resource in the pack's folder (e.g. <c>Definitions/&lt;file&gt;</c>).</summary>
    public static string ReadText(string resource) => ReadPackResource(typeof(CoachPack).Assembly, PackId, resource);
}
