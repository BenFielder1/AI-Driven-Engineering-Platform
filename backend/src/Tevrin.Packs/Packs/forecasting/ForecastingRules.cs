namespace Tevrin.Packs.Forecasting;

/// <summary>
/// FR-518 (1.0.0, §4.121): the forecasting rules, embedded as <c>Rules/&lt;key&gt;.rule.yaml</c>, and FR-519's aliases from
/// each 0.9.0 guard or handler name they replaced. A run pinned to the 0.9.0 <c>forecast</c> definition runs these rules
/// where it names the old names, and a check rule's findings keep the old name (<c>forecasting.market-open: O1: …</c>).
/// 1.1.0 (FR-621): the snapshot and price stages are data sources (<c>polymarket-market</c>, <c>polymarket-price</c>) read
/// by computations (<c>market-snapshot</c>, <c>market-price</c>, FR-620), so Polymarket's JSON is parsed in the rules.
/// Stays compiled (an FR-622 built-in), re-checked against relaxed parity:
/// <list type="bullet">
/// <item><c>forecasting.resolve</c> fails parity rule 1 on
/// <c>FR415_a_vetoed_run_with_no_consensus_completes_its_check_with_no_market_request_outcome_or_output</c>: 0.9.0 completes
/// a check on a run with no <c>consensus</c> with no output. As a computation with a <c>fetch</c> input (FR-620) the check
/// can only wait, fail, or complete with its <c>output</c> artefact, which it always writes; so that case either changes
/// its decision (wait or fail) or stores a <c>resolution</c> for a run that never forecast. Its data source also always
/// sends its request first, so with the market data unavailable the check would fail where 0.9.0 completes. Missing: a
/// computation that can complete with no output (and a condition on a <c>fetch</c> input).</item>
/// </list>
/// So <c>Tevrin.Infrastructure/MarketData/Polymarket</c> keeps one caller, <c>resolve</c>, and stays (D-1.0.0-51); the
/// snapshot and price reach Polymarket through the pack's <c>BASE_URL</c> secret, which falls back to the same setting.
/// </summary>
public static class ForecastingRules
{
    /// <summary>FR-411, §4.93 O1–O3: the veto on <c>snapshot</c> (was <see cref="ForecastingGuardNames.MarketOpen"/>).</summary>
    public const string MarketOpen = "market-open";

    /// <summary>FR-414, §4.94: the aggregate → <c>consensus</c>, a computation (was
    /// <see cref="ForecastingHandlerNames.Combine"/>).</summary>
    public const string Combine = "combine";

    /// <summary>FR-414, §4.94 S1: <c>combine</c>'s disagreement rule (was <see cref="ForecastingGuardNames.Spread"/>).</summary>
    public const string Spread = "spread";

    /// <summary>FR-412 N1–N3 (1.1.0 FR-621): validates <c>news_brief</c> on <c>news</c> (was
    /// <see cref="ForecastingGuardNames.NewsGrounding"/>); its findings come check by check rather than fact by fact.</summary>
    public const string NewsGrounding = "news-grounding";

    /// <summary>FR-416, §4.96 (1.1.0 FR-621): <c>calibration_stats</c>, a computation (was
    /// <see cref="ForecastingHandlerNames.CalibrationStats"/>).</summary>
    public const string CalibrationStats = "calibration-stats";

    /// <summary>FR-408, FR-411 (1.1.0 FR-621): the data source that reads the request's market or event.</summary>
    public const string PolymarketMarket = "polymarket-market";

    /// <summary>FR-410, FR-411 (1.1.0 FR-621): the data source that reads the run's market again for its price.</summary>
    public const string PolymarketPrice = "polymarket-price";

    /// <summary>FR-411 (1.1.0 FR-621): <c>market</c> from <see cref="PolymarketMarket"/>, a computation (was
    /// <see cref="ForecastingHandlerNames.MarketSnapshot"/>).</summary>
    public const string MarketSnapshot = "market-snapshot";

    /// <summary>FR-410, FR-411 (1.1.0 FR-621): <c>market_price</c> from <see cref="PolymarketPrice"/>, a computation (was
    /// <see cref="ForecastingHandlerNames.MarketPrice"/>).</summary>
    public const string MarketPrice = "market-price";

    /// <summary>The rule keys, in registration order.</summary>
    public static IReadOnlyList<string> All { get; } =
        [MarketOpen, Combine, Spread, NewsGrounding, CalibrationStats, PolymarketMarket, PolymarketPrice, MarketSnapshot, MarketPrice];

    /// <summary>FR-519: each converted 0.9.0 name and the rule that replaced it.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ForecastingGuardNames.MarketOpen] = MarketOpen,
        [ForecastingHandlerNames.Combine] = Combine,
        [ForecastingGuardNames.Spread] = Spread,
        [ForecastingGuardNames.NewsGrounding] = NewsGrounding,
        [ForecastingHandlerNames.CalibrationStats] = CalibrationStats,
        [ForecastingHandlerNames.MarketSnapshot] = MarketSnapshot,
        [ForecastingHandlerNames.MarketPrice] = MarketPrice,
    };
}
