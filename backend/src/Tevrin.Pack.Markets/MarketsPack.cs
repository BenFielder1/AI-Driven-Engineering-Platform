using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Markets;

/// <summary>
/// FR-418: the market research desk pack. It registers <c>market-research</c>, the JSON artifacts' schemas, the agents'
/// prompt templates, the risk manager's job type, the context names the host fills (<c>side</c>, <c>grades</c>), and its
/// guard and handler names. It registers no tools, and no handler is external: decisions are paper records and nothing
/// is traded (FR-425, D-0.9.0-18). It references only the engine (D-0.7.0-23) and makes no network calls: the host
/// implements <see cref="IPriceHistorySource"/>. The pipeline is engine-controlled (the default
/// <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class MarketsPack : IPipelinePack
{
    /// <summary>The pack id (D-0.9.0-23): the namespace of its guard and handler names.</summary>
    public const string PackId = "markets";

    /// <summary>FR-421, D-0.9.0-23: the pipeline id of <c>market-research.pipeline.yaml</c>.</summary>
    public const string PipelineId = "market-research";

    public const string DefinitionName = "market-research.pipeline.yaml";

    public string Id => PackId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        using (var yaml = OpenDefinition(DefinitionName))
        {
            registry.AddDefinition(DefinitionName, yaml);
        }

        foreach (var artifact in MarketsArtifacts.Json)
        {
            var schema = MarketsArtifacts.SchemaOf(artifact);
            registry.AddSchema(schema, ReadText("Schemas/" + schema));
        }

        foreach (var prompt in MarketsPrompts.All)
        {
            registry.AddPrompt(prompt, ReadText("Prompts/" + prompt + ".md"));
        }

        foreach (var context in MarketsPrompts.ContextNames)
        {
            registry.AddContextName(context);
        }

        foreach (var jobType in MarketsJobTypes.All)
        {
            registry.AddJobType(jobType);
        }

        foreach (var guard in MarketsGuardNames.All)
        {
            registry.AddGuard(guard);
        }

        foreach (var handler in MarketsHandlerNames.All)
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
        typeof(MarketsPack).Assembly.GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException($"'{resource}' is not embedded in {typeof(MarketsPack).Assembly.GetName().Name}.");
}
