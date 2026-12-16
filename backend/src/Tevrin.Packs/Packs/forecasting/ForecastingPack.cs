using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Forecasting;

/// <summary>
/// FR-407: the forecasting desk pack. It registers <c>forecast</c> and <c>forecast-calibration</c>, the JSON artifacts'
/// schemas, the agents' prompt templates, the forecasters' job types, its guard and handler names, and (1.0.0, FR-518,
/// FR-519) its rule files and the aliases from the converted 0.9.0 names. It registers no
/// tools, and no handler is external: the desk only reads public market data and never bets (D-0.9.0-18). It references
/// only the engine (D-0.7.0-23) and makes no network calls: the host implements <see cref="IPredictionMarketSource"/>.
/// Both pipelines are engine-controlled (the default <see cref="IPipelinePack.RunControlOf"/>).
/// </summary>
public sealed class ForecastingPack : EmbeddedPack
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

    public override string Id => PackId;

    protected override IEnumerable<string> Definitions => DefinitionNames;

    protected override IEnumerable<string> Schemas => ForecastingArtifacts.Json.Select(ForecastingArtifacts.SchemaOf);

    protected override IEnumerable<string> Prompts => ForecastingPrompts.All;

    protected override IEnumerable<string> JobTypes => ForecastingJobTypes.All;

    protected override IEnumerable<string> Guards => ForecastingGuardNames.All;

    protected override IEnumerable<string> Handlers => ForecastingHandlerNames.All;

    /// <summary>FR-518 (1.0.0): the rules that replaced the converted guards and handler.</summary>
    protected override IEnumerable<string> Rules => ForecastingRules.All;

    /// <summary>FR-519 (1.0.0): each converted 0.9.0 name and its rule, so runs pinned to 0.9.0 keep working.</summary>
    protected override IEnumerable<KeyValuePair<string, string>> Aliases => ForecastingRules.Aliases;

    /// <summary>An embedded definition, by its name (<see cref="DefinitionNames"/>).</summary>
    public static Stream OpenDefinition(string name) => OpenPackResource(typeof(ForecastingPack).Assembly, PackId, DefinitionsFolder + name);

    /// <summary>The text (UTF-8) of a resource in the pack's folder (e.g. <c>Definitions/&lt;file&gt;</c>).</summary>
    public static string ReadText(string resource) => ReadPackResource(typeof(ForecastingPack).Assembly, PackId, resource);
}
