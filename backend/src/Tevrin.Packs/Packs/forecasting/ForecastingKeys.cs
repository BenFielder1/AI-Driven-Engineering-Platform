using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Packs.Forecasting;

/// <summary>FR-410, FR-416: the agent keys of <c>forecast</c> and <c>forecast-calibration</c>.</summary>
public static class ForecastingAgents
{
    public const string NewsAnalyst = "news-analyst";

    /// <summary>The <c>forecast</c> stage's primary agent. Its fan-out runs the three bound forecasters instead (FR-345), so
    /// it never runs on its own; it exists because a fan-out stage is an agent stage.</summary>
    public const string Forecaster = "forecaster";

    public const string BaseRate = "forecaster-base-rate";

    public const string News = "forecaster-news";

    public const string Skeptic = "forecaster-skeptic";

    public const string DeskWriter = "desk-writer";

    public const string CalibrationWriter = "calibration-writer";

    /// <summary>§4.94: the forecasters in agent order (base-rate, news, skeptic), the fan-out's branch order.</summary>
    public static IReadOnlyList<string> Forecasters { get; } = [BaseRate, News, Skeptic];

    public static IReadOnlyList<string> All { get; } = [NewsAnalyst, Forecaster, BaseRate, News, Skeptic, DeskWriter, CalibrationWriter];
}

/// <summary>FR-409, FR-416: the artifact keys of the forecasting pipelines.</summary>
public static class ForecastingArtifacts
{
    /// <summary>The run's input (the webhook trigger's payload): the market slug or URL and pasted news.</summary>
    public const string ForecastRequest = "forecast_request";

    /// <summary>§4.93: the market's question, rules and dates, with no price.</summary>
    public const string Market = "market";

    /// <summary>§4.93: the Yes price and volume when the run read them. The forecasters never get it (FR-413).</summary>
    public const string MarketPrice = "market_price";

    public const string NewsBrief = "news_brief";

    /// <summary>FR-413: one per forecaster branch.</summary>
    public const string Forecast = "forecast";

    /// <summary>§4.94: the combined forecast.</summary>
    public const string Consensus = "consensus";

    public const string ForecastBrief = "forecast_brief";

    /// <summary>§4.95: the resolve follow-up's output (<c>{ resolution }</c>) when the market settles.</summary>
    public const string Resolution = "resolution";

    /// <summary>§4.96: <c>forecast-calibration</c>'s stats.</summary>
    public const string CalibrationStats = "calibration_stats";

    public const string CalibrationReport = "calibration_report";

    /// <summary>The JSON artifacts, each with a schema in <c>artifacts/</c>.</summary>
    public static IReadOnlyList<string> Json { get; } =
        [ForecastRequest, Market, MarketPrice, NewsBrief, Forecast, Consensus, Resolution, CalibrationStats];

    /// <summary>The Markdown artifacts (no schema).</summary>
    public static IReadOnlyList<string> Markdown { get; } = [ForecastBrief, CalibrationReport];

    /// <summary>The JSON Schema file a JSON artifact names.</summary>
    public static string SchemaOf(string artifactKey) => artifactKey + ".schema.json";
}

/// <summary>FR-410: the declared outcomes of <c>forecast</c>, all <c>probability_brier</c>, recorded by
/// <c>forecasting.resolve</c> (FR-415).</summary>
public static class ForecastingMetrics
{
    /// <summary>Each forecaster's branch of <c>forecast</c> (path <c>probability</c>).</summary>
    public const string Forecasters = "forecasters";

    /// <summary>The desk's combined forecast (<c>combine</c>'s <c>consensus</c>, path <c>probability</c>).</summary>
    public const string Desk = "desk";

    /// <summary>The market's own Yes price, as a baseline (<c>price</c>'s <c>market_price</c>, path <c>yesPrice</c>).</summary>
    public const string Market = "market";

    public static IReadOnlyList<string> All { get; } = [Forecasters, Desk, Market];
}

/// <summary>FR-410, FR-416: the gates the pipelines can show. Neither declares one (nothing is acted on); only the
/// engine's escalation, when the news analyst's last attempt still breaks the grounding rules.</summary>
public static class ForecastingGates
{
    public static IReadOnlyList<string> All { get; } = [EngineGates.Escalation];
}

/// <summary>FR-411, FR-412, FR-414: the pack's guard names (namespaced by <see cref="ForecastingPack.PackId"/>). FR-518
/// (1.0.0): <see cref="All"/> are the guards that stay compiled; the others are 0.9.0 names, now aliases of the rules that
/// replaced them (<see cref="ForecastingRules.Aliases"/>), which no class implements.</summary>
public static class ForecastingGuardNames
{
    /// <summary>FR-411, §4.93 O1–O3: 0.9.0's veto on <c>snapshot</c>; an alias of <see cref="ForecastingRules.MarketOpen"/>.</summary>
    public const string MarketOpen = "forecasting.market-open";

    /// <summary>FR-412 N1–N3: 0.9.0's and 1.0.0's check of <c>news_brief</c>; an alias of
    /// <see cref="ForecastingRules.NewsGrounding"/> (1.1.0).</summary>
    public const string NewsGrounding = "forecasting.news-grounding";

    /// <summary>FR-414, §4.94: 0.9.0's disagreement guard on <c>combine</c>; an alias of
    /// <see cref="ForecastingRules.Spread"/>.</summary>
    public const string Spread = "forecasting.spread";

    /// <summary>The guards the pack registers (compiled).</summary>
    public static IReadOnlyList<string> All { get; } = [];
}

/// <summary>FR-411, FR-414, FR-415, FR-416: the stage handler names the pack registers. None is external: the desk
/// only reads public market data and never bets. FR-518 (1.0.0): <see cref="All"/> are the handlers that stay compiled;
/// <see cref="Combine"/> is a 0.9.0 name, now an alias of the computation that replaced it (<see cref="ForecastingRules.Aliases"/>),
/// which no class implements.</summary>
public static class ForecastingHandlerNames
{
    /// <summary>FR-411: 0.9.0's and 1.0.0's snapshot handler; an alias of <see cref="ForecastingRules.MarketSnapshot"/> (1.1.0).</summary>
    public const string MarketSnapshot = "forecasting.market-snapshot";

    /// <summary>FR-411: 0.9.0's and 1.0.0's price handler; an alias of <see cref="ForecastingRules.MarketPrice"/> (1.1.0).</summary>
    public const string MarketPrice = "forecasting.market-price";

    /// <summary>FR-414, §4.94: 0.9.0's aggregate handler on <c>combine</c>; an alias of <see cref="ForecastingRules.Combine"/>.</summary>
    public const string Combine = "forecasting.combine";

    public const string Resolve = "forecasting.resolve";

    public const string CalibrationStats = "forecasting.calibration-stats";

    /// <summary>The handlers the pack registers (compiled).</summary>
    public static IReadOnlyList<string> All { get; } = [Resolve];
}

/// <summary>FR-410: the job types of the forecasters' <c>agents:</c> bindings (a binding needs a registered job type,
/// D-0.7.0-42).</summary>
public static class ForecastingJobTypes
{
    public const string BaseRate = "forecasting.forecast-base-rate";

    public const string News = "forecasting.forecast-news";

    public const string Skeptic = "forecasting.forecast-skeptic";

    public static IReadOnlyList<string> All { get; } = [BaseRate, News, Skeptic];
}

/// <summary>FR-407: the prompt template names (from <c>agents/&lt;key&gt;.md</c>, FR-623).</summary>
public static class ForecastingPrompts
{
    public const string NewsAnalyst = "forecasting.news-analyst";

    public const string Forecaster = "forecasting.forecaster";

    public const string BaseRate = "forecasting.forecaster-base-rate";

    public const string News = "forecasting.forecaster-news";

    public const string Skeptic = "forecasting.forecaster-skeptic";

    public const string DeskWriter = "forecasting.desk-writer";

    public const string CalibrationWriter = "forecasting.calibration-writer";

    public static IReadOnlyList<string> All { get; } = [NewsAnalyst, Forecaster, BaseRate, News, Skeptic, DeskWriter, CalibrationWriter];
}
