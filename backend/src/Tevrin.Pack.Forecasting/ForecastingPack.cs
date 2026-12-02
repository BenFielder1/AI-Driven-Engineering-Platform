using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Forecasting;

/// <summary>
/// FR-407: the forecasting desk pack. It registers <c>forecast</c> and <c>forecast-calibration</c>, the JSON artifacts'
/// schemas, the agents' prompt templates, the forecasters' job types, and its guard and handler names. It registers no
/// tools, and no handler is external: the desk only reads public market data and never bets (D-0.9.0-18). It references
/// only the engine (D-0.7.0-23) and makes no network calls: the host implements <see cref="IPredictionMarketSource"/>.
/// Both pipelines are engine-controlled (the default <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class ForecastingPack : IPipelinePack
{
    /// <summary>The pack id (D-0.9.0-23): the namespace of its guard and handler names.</summary>
    public const string PackId = "forecasting";

    /// <summary>FR-410, D-0.9.0-23: the pipeline id of <c>forecast.pipeline.yaml</c>.</summary>
    public const string ForecastPipelineId = "forecast";

    /// <summary>FR-416, D-0.9.0-23: the pipeline id of <c>forecast-calibration.pipeline.yaml</c>.</summary>
    public const string CalibrationPipelineId = "forecast-calibration";

    public const string ForecastDefinitionName = "forecast.pipeline.yaml";

    public const string CalibrationDefinitionName = "forecast-calibration.pipeline.yaml";

    public static IReadOnlyList<string> DefinitionNames { get; } = [ForecastDefinitionName, CalibrationDefinitionName];

    public string Id => PackId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        foreach (var name in DefinitionNames)
        {
            using var yaml = OpenDefinition(name);
            registry.AddDefinition(name, yaml);
        }

        foreach (var artifact in ForecastingArtifacts.Json)
        {
            var schema = ForecastingArtifacts.SchemaOf(artifact);
            registry.AddSchema(schema, ReadText("Schemas/" + schema));
        }

        foreach (var prompt in ForecastingPrompts.All)
        {
            registry.AddPrompt(prompt, ReadText("Prompts/" + prompt + ".md"));
        }

        foreach (var jobType in ForecastingJobTypes.All)
        {
            registry.AddJobType(jobType);
        }

        foreach (var guard in ForecastingGuardNames.All)
        {
            registry.AddGuard(guard);
        }

        foreach (var handler in ForecastingHandlerNames.All)
        {
            registry.AddStageHandler(handler, external: false);
        }
    }

    /// <summary>An embedded definition, by its name (<see cref="DefinitionNames"/>).</summary>
    public static Stream OpenDefinition(string name) => Open("Definitions/" + name);

    /// <summary>An embedded resource's text (UTF-8).</summary>
    public static string ReadText(string resource)
    {
        using var stream = Open(resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static Stream Open(string resource) =>
        typeof(ForecastingPack).Assembly.GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException($"'{resource}' is not embedded in {typeof(ForecastingPack).Assembly.GetName().Name}.");
}
