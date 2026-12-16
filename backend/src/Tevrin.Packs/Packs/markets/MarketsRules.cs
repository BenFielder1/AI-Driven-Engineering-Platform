namespace Tevrin.Packs.Markets;

/// <summary>
/// FR-518 (1.0.0, §4.121): the market research rules, embedded as <c>Rules/&lt;key&gt;.rule.yaml</c>, and FR-519's aliases
/// from each 0.9.0 guard or handler name they replaced. A run pinned to the 0.9.0 <c>market-research</c> definition runs
/// these rules where it names the old names, and a check rule's findings keep the old name
/// (<c>markets.universe: U2: …</c>). Stay compiled, each because it can't give 0.9.0's findings or artefacts on every input
/// a real run can produce:
/// <list type="bullet">
/// <item><c>markets.price-snapshot</c>: its two requests go to two bases (the asset to the paper API's
/// <c>ASSET_BASE_URL</c>, the bars to <c>DATA_BASE_URL</c>) where a data source has one; a malformed symbol is
/// <c>MARKET_DATA_NOT_FOUND</c> with no request, and missing keys fail with the adapter's own message (FR-419); and
/// <c>vol20</c> is worked in double precision over the log returns, which a data source's <c>shape</c> (decimal arithmetic)
/// can't repeat bit for bit.</item>
/// <item><c>markets.case-grounding</c>: an agent reply that isn't JSON is reported with the JSON parser's own message
/// (<c>scan is not valid JSON: 'T' is an invalid start of a value. …</c>), which no formula can write; and findings come
/// point by point (C3, then each C1, then each C2 quoted as written), where separate C1 and C2 checks group them by
/// check.</item>
/// <item><c>markets.risk-limits</c>: as case-grounding, a <c>proposal</c> reply that isn't JSON is reported with the
/// parser's message.</item>
/// <item><c>markets.grade</c>: one stage is a computation or a data source, not both; a data source can't wait or record
/// outcomes, a computation's outcomes carry no note (<c>NVDA closed 101.5 on …</c>), and a run with no decision completes
/// its check with its own message and no request.</item>
/// </list>
/// So <c>Tevrin.Infrastructure/MarketData/Alpaca</c> keeps its callers and stays (D-1.0.0-51).
/// </summary>
public static class MarketsRules
{
    /// <summary>FR-422, §4.97 U1–U3: the veto on <c>snapshot</c> (was <see cref="MarketsGuardNames.Universe"/>).</summary>
    public const string Universe = "universe";

    /// <summary>FR-425: the <c>decision_record</c>, a computation (was <see cref="MarketsHandlerNames.Record"/>).</summary>
    public const string Record = "record";

    /// <summary>The rule keys, in registration order.</summary>
    public static IReadOnlyList<string> All { get; } = [Universe, Record];

    /// <summary>FR-519: each converted 0.9.0 name and the rule that replaced it.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [MarketsGuardNames.Universe] = Universe,
        [MarketsHandlerNames.Record] = Record,
    };
}
