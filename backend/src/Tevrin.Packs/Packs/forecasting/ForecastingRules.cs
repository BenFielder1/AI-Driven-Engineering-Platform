using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Forecasting;

/// <summary>
/// FR-518 (1.0.0, §4.121): the forecasting rules, embedded as <c>Rules/&lt;key&gt;.rule.yaml</c>, and FR-519's aliases from
/// each 0.9.0 guard or handler name they replaced. A run pinned to the 0.9.0 <c>forecast</c> definition runs these rules
/// where it names the old names, and a check rule's findings keep the old name (<c>forecasting.market-open: O1: …</c>).
/// Stay compiled:
/// <list type="bullet">
/// <item><c>forecasting.news-grounding</c>: N1–N3 come fact by fact, and N3 quotes each number as written
/// (<c>"1,200"</c>), which only <c>numbers_grounded</c> does; that is a check of its own, so the per-fact order can't be
/// kept.</item>
/// <item><c>forecasting.market-snapshot</c>: a bare slug is a market's, and only when no market has it an event's (a
/// second request after a 404), and the slug or URL is parsed before any request (an unparseable one is
/// <c>MARKET_DATA_NOT_FOUND</c> with no request). A data source makes every request it declares and fails on a "not
/// found" status.</item>
/// <item><c>forecasting.market-price</c>: it reads the market through the same <see cref="IPredictionMarketSource"/> as
/// the snapshot and the checks (the tests count those reads), falls back to the request's slug or URL, and fails a market
/// with no Yes price with its own message; a data source has no <c>fail_when</c>.</item>
/// <item><c>forecasting.resolve</c>: one stage is a computation or a data source, not both; a data source can't wait or
/// record outcomes, a computation's outcomes carry no note (<c>Market … resolved yes.</c>), and a run with no consensus
/// completes its check with no request.</item>
/// <item><c>forecasting.calibration-stats</c>: the scores reach a rule as shortest round-trip doubles
/// (<c>0.13912900000000002</c>) where 0.9.0 reads them to 15 significant digits, which no function does, and
/// <c>forecasters</c> is keyed by branch label with empty groups left out, which a map literal's fixed keys can't
/// write.</item>
/// </list>
/// So <c>Tevrin.Infrastructure/MarketData/Polymarket</c> keeps its callers and stays (D-1.0.0-51).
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

    /// <summary>The rule keys, in registration order.</summary>
    public static IReadOnlyList<string> All { get; } = [MarketOpen, Combine, Spread];

    /// <summary>FR-519: each converted 0.9.0 name and the rule that replaced it.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ForecastingGuardNames.MarketOpen] = MarketOpen,
        [ForecastingHandlerNames.Combine] = Combine,
        [ForecastingGuardNames.Spread] = Spread,
    };
}
