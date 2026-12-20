namespace Tevrin.Packs.Markets;

/// <summary>FR-622 (1.1.0): the market research desk's built-ins (SPEC §4.130; why each stays in C# is in
/// <see cref="MarketsRules"/>).</summary>
public static class MarketsBuiltIns
{
    public static IReadOnlyList<PackBuiltIn> All { get; } =
    [
        new(MarketsPack.PackId, MarketsGuardNames.CaseGrounding, PackBuiltInKind.Guard, "Case grounding",
            "Checks that the scan, a case or a rebuttal is grounded in the price snapshot and the request (and a rebuttal in the case it "
            + "answers); which it checks depends on the stage's output, so one guard serves the scan, both cases and both rebuttals.",
            ["price_snapshot", "research_request", "bull_case", "bear_case"], []),
        new(MarketsPack.PackId, MarketsHandlerNames.PriceSnapshot, PackBuiltInKind.Handler, "Read the prices",
            "Reads the requested symbol's asset and its daily bars over the 380 days before the run's start from Alpaca (on the "
            + "operator's data feed), and stores them with the derived price figures; a market data failure fails the stage with its code.",
            ["research_request"], ["Alpaca"]),
        new(MarketsPack.PackId, MarketsHandlerNames.Grade, PackBuiltInKind.Handler, "Grade the decision",
            "Checks once a day, for up to 45 days, the bars since the entry date: it records the 1, 5 and 20-day returns as they are "
            + "reached, and at 20 bars the direction, then completes.",
            ["decision_record"], ["Alpaca"]),
    ];
}
