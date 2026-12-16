using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Packs.Markets;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-418–FR-427 (M81): the market research samples the end-to-end tests drive and the pack's unit tests check against the
/// schemas and rules (this file is linked into <c>Tevrin.Packs.Tests</c>, so it uses pack types only). The history
/// is 59 closes of 93.15 and a last close of 100.00 on Monday 2030-12-02, so the snapshot has <c>pctFromSma50</c> 7.2
/// (§4.98's example) and an entry close of 100.00 (§4.100's example). After it, one bar per weekday: bar 1 closes 101.50,
/// bar 5 97.20 and bar 20 108.00.
/// </summary>
public static class MarketsFlowSamples
{
    public const string Symbol = "NVDA";

    public const string Sector = "tech";

    public static readonly DateOnly EntryDate = new(2030, 12, 2);

    /// <summary>The run's start: after Monday's session (bars count from 21:00 UTC on their date).</summary>
    public static readonly DateTimeOffset Start = new(2030, 12, 2, 22, 0, 0, TimeSpan.Zero);

    /// <summary>§4.99's limits (5 and 25) and a restricted symbol.</summary>
    public const string DeskProfile = """{ "maxPositionPct": 5, "maxSectorPct": 25, "allowShort": false, "minConviction": 3, "restricted": ["GME"] }""";

    /// <summary>§4.99: AAPL (tech, 3%) and MSFT (tech, 18%).</summary>
    public const string Portfolio = """{ "positions": [ { "symbol": "AAPL", "sector": "tech", "valuePct": 3 }, { "symbol": "MSFT", "sector": "tech", "valuePct": 18 } ] }""";

    public const string NewsText = "Nvidia said data-centre revenue rose 35% from a year earlier, and guided above estimates.";

    public static string Request(string symbol = Symbol) =>
        $$"""{ "symbol": "{{symbol}}", "sector": "{{Sector}}", "news": [ { "id": "n1", "title": "Results", "text": "{{NewsText}}", "publishedAt": "2030-11-20" } ] }""";

    public static MarketAsset Asset(string symbol = Symbol, bool tradable = true, string assetClass = MarketAsset.UsEquity) =>
        new(symbol, "NVIDIA Corporation Common Stock", "NASDAQ", assetClass, tradable);

    private static DailyBar Bar(DateOnly date, decimal close) => new(date, close, close + 0.5m, close - 0.5m, close, 1_000_000);

    /// <summary>The 60 weekday bars up to and including <see cref="EntryDate"/>.</summary>
    public static IReadOnlyList<DailyBar> History { get; } = BuildHistory();

    /// <summary>25 weekday bars after <see cref="EntryDate"/>: §4.100's closes at bars 1, 5 and 20.</summary>
    public static IReadOnlyList<DailyBar> After { get; } = BuildAfter();

    public static IReadOnlyList<DailyBar> AllBars { get; } = [.. History, .. After];

    /// <summary>The bars of <see cref="AllBars"/> dated from <paramref name="since"/> to <paramref name="until"/>, as a source
    /// returns them (it doesn't know whether the last session is finished; the pack does).</summary>
    public static IReadOnlyList<DailyBar> Between(DateTimeOffset since, DateTimeOffset until) =>
        [.. AllBars.Where(b => b.Date >= DateOnly.FromDateTime(since.UtcDateTime) && b.Date <= DateOnly.FromDateTime(until.UtcDateTime))];

    public static string Snapshot(string symbol = Symbol, int bars = 60) =>
        PriceSnapshotRules.SnapshotJson(Asset(symbol), History.Skip(History.Count - bars), Start);

    private static List<DailyBar> BuildHistory()
    {
        var dates = new List<DateOnly>();
        for (var d = EntryDate; dates.Count < 60; d = d.AddDays(-1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                dates.Insert(0, d);
            }
        }

        return [.. dates.Select((d, i) => Bar(d, i == dates.Count - 1 ? 100.00m : 93.15m))];
    }

    private static List<DailyBar> BuildAfter()
    {
        var bars = new List<DailyBar>();
        for (var d = EntryDate.AddDays(1); bars.Count < 25; d = d.AddDays(1))
        {
            if (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            var k = bars.Count + 1;
            bars.Add(Bar(d, k switch { 1 => 101.50m, 5 => 97.20m, 20 => 108.00m, _ => 100m + (k / 10m) }));
        }

        return bars;
    }

    /// <summary>§4.98 attempt 1: "9%" isn't <c>pctFromSma50</c> (7.2).</summary>
    public const string ScanAttemptOne = """
        { "setup": "A sharp move up after results.", "catalysts": ["Results"], "keyQuestions": ["Can it hold?"],
          "points": [ { "text": "Trades 9% above its 50-day average", "refs": ["price:pctFromSma50"] } ] }
        """;

    public const string ScanFinding = "C2: points[0] states \"9\", which isn't in its refs";

    public const string Scan = """
        { "setup": "A sharp move up after results.", "catalysts": ["Results"], "keyQuestions": ["Can it hold?"],
          "points": [ { "text": "Trades 7.2% above its 50-day average", "refs": ["price:pctFromSma50"] } ] }
        """;

    public const string BullThesis = "Bull thesis: results reset the trend higher.";

    public const string BullCase = """
        { "thesis": "Bull thesis: results reset the trend higher.", "risks": ["A broad sell-off"],
          "points": [ { "text": "The last close of 100 is 7.2% above its 50-day average", "refs": ["price:lastClose", "price:pctFromSma50"] },
                      { "text": "Data-centre revenue rose 35%", "refs": ["news:n1"] } ] }
        """;

    public const string BearThesis = "Bear thesis: the move is stretched and priced in.";

    public const string BearCase = """
        { "thesis": "Bear thesis: the move is stretched and priced in.", "risks": ["Another beat"],
          "points": [ { "text": "Its 20-day return is 7.4% in one jump", "refs": ["price:return20d"] },
                      { "text": "It sits at its 52-week high of 100.5", "refs": ["price:high52w"] } ] }
        """;

    public const string BullRebuttal = """
        { "points": [ { "text": "The 7.4% jump came on 35% revenue growth", "refs": ["case:1", "news:n1"] } ], "concessions": ["It is at a high"] }
        """;

    public const string BearRebuttal = """
        { "points": [ { "text": "A 7.2% stretch above the 50-day average often fades", "refs": ["case:1"] } ], "concessions": ["Revenue grew"] }
        """;

    /// <summary>§4.99 attempt 1: buy 8%, stop 10 → K1 and K2.</summary>
    public const string ProposalAttemptOne = """
        { "action": "buy", "sizePct": 8, "stopPct": 10, "horizonDays": 30, "upProbability": 0.65, "conviction": 4,
          "thesis": "Results reset the trend.", "invalidation": "A close below 93.", "rationale": "The bull case answers the stretch." }
        """;

    public static IReadOnlyList<string> ProposalFindings { get; } =
        ["K1: size 8% is over the 5% limit", "K2: tech would be 29%, over 25%"];

    /// <summary>§4.99 attempt 2: buy 4% → tech is 25% → passes.</summary>
    public const string Proposal = """
        { "action": "buy", "sizePct": 4, "stopPct": 10, "horizonDays": 30, "upProbability": 0.65, "conviction": 4,
          "thesis": "Results reset the trend.", "invalidation": "A close below 93.", "rationale": "The bull case answers the stretch." }
        """;

    public const string RiskApprove = """{ "approve": true }""";

    public const string RiskVetoFinding = "The thesis ignores the bear point that it sits at its 52-week high";

    public const string RiskVeto = """{ "findings": ["The thesis ignores the bear point that it sits at its 52-week high"] }""";

    public static IReadOnlyList<string> BullLessons { get; } =
        ["Name the date of the next catalyst before calling a trend.", "Weigh how far price sits above the 50-day average."];

    public const string Postmortem = """
        { "summary": "Up 8% after 20 trading days, as called.", "calledRight": true,
          "lessons": { "bull": ["Name the date of the next catalyst before calling a trend.", "Weigh how far price sits above the 50-day average."],
                       "bear": ["Say what would make the stretch fade."], "pm": [] } }
        """;

    public const string PostmortemVetoed = """
        { "summary": "The run was vetoed, so nothing was decided or graded.", "calledRight": false, "lessons": { "bull": [], "bear": [], "pm": [] } }
        """;
}
