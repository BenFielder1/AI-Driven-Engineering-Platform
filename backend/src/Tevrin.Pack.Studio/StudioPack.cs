using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Studio;

/// <summary>
/// FR-398: the content studio pack. It registers <c>Definitions/content-studio.pipeline.yaml</c>, the JSON artifacts'
/// schemas, the agents' prompt templates, the fact-checker binding's job type, and its guard and handler names. FR-405:
/// it registers no tools, and its handler isn't external, so nothing is published or fetched (D-0.9.0-17). It references
/// only the engine (D-0.7.0-23); the host binds the guards and the handler by name. The pipeline is engine-controlled
/// (the default <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class StudioPack : IPipelinePack
{
    /// <summary>The pack id (D-0.9.0-23): the namespace of its guard and handler names (<c>studio.render</c>).</summary>
    public const string PackId = "studio";

    /// <summary>FR-400, D-0.9.0-23: the pipeline id of <c>content-studio.pipeline.yaml</c>.</summary>
    public const string PipelineId = "content-studio";

    public const string DefinitionName = "content-studio.pipeline.yaml";

    public string Id => PackId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        using (var yaml = OpenDefinition(DefinitionName))
        {
            registry.AddDefinition(DefinitionName, yaml);
        }

        foreach (var artifact in StudioArtifacts.Json)
        {
            var schema = StudioArtifacts.SchemaOf(artifact);
            registry.AddSchema(schema, ReadText("Schemas/" + schema));
        }

        foreach (var prompt in StudioPrompts.All)
        {
            registry.AddPrompt(prompt, ReadText("Prompts/" + prompt + ".md"));
        }

        foreach (var jobType in StudioJobTypes.All)
        {
            registry.AddJobType(jobType);
        }

        foreach (var guard in StudioGuardNames.All)
        {
            registry.AddGuard(guard);
        }

        foreach (var handler in StudioHandlerNames.All)
        {
            registry.AddStageHandler(handler, external: false);
        }
    }

    /// <summary>An embedded definition, by its name (<see cref="DefinitionName"/>).</summary>
    public static Stream OpenDefinition(string name) => Open("Definitions/" + name);

    /// <summary>An embedded resource's text (UTF-8).</summary>
    public static string ReadText(string resource)
    {
        using var stream = Open(resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static Stream Open(string resource) =>
        typeof(StudioPack).Assembly.GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException($"'{resource}' is not embedded in {typeof(StudioPack).Assembly.GetName().Name}.");
}
