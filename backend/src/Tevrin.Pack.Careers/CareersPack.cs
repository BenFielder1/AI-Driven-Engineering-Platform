using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Careers;

/// <summary>
/// FR-378: the job applications pack. It registers <c>Definitions/job-application.pipeline.yaml</c> and
/// <c>Definitions/job-digest.pipeline.yaml</c>, the JSON artifacts' schemas, the agents' prompt templates, the fact-checker
/// bindings' job types, the <c>stage_id</c> context name (FR-385), and its guard and handler names. FR-388: it registers no
/// tools, and none of its handlers is external, so nothing leaves Tevrin. It references only the engine (D-0.7.0-23); the
/// host binds the guards and handlers by name. Both pipelines are engine-controlled (the default
/// <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class CareersPack : IPipelinePack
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

    public string Id => PackId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        foreach (var name in DefinitionNames)
        {
            using var yaml = OpenDefinition(name);
            registry.AddDefinition(name, yaml);
        }

        foreach (var artifact in CareersArtifacts.Json)
        {
            var schema = CareersArtifacts.SchemaOf(artifact);
            registry.AddSchema(schema, ReadText("Schemas/" + schema));
        }

        foreach (var prompt in CareersPrompts.All)
        {
            registry.AddPrompt(prompt, ReadText("Prompts/" + prompt + ".md"));
        }

        registry.AddContextName(CareersPrompts.StageIdContext);

        foreach (var jobType in CareersJobTypes.All)
        {
            registry.AddJobType(jobType);
        }

        foreach (var guard in CareersGuardNames.All)
        {
            registry.AddGuard(guard);
        }

        foreach (var handler in CareersHandlerNames.All)
        {
            registry.AddStageHandler(handler, external: false);
        }
    }

    /// <summary>An embedded definition, by its name (e.g. <see cref="ApplicationDefinitionName"/>).</summary>
    public static Stream OpenDefinition(string name) => Open("Definitions/" + name);

    /// <summary>An embedded resource's text (UTF-8).</summary>
    public static string ReadText(string resource)
    {
        using var stream = Open(resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static Stream Open(string resource) =>
        typeof(CareersPack).Assembly.GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException($"'{resource}' is not embedded in {typeof(CareersPack).Assembly.GetName().Name}.");
}
