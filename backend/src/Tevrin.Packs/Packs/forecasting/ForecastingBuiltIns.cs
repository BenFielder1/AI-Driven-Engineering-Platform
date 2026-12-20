namespace Tevrin.Packs.Forecasting;

/// <summary>FR-622 (1.1.0): the forecasting desk's built-in (SPEC §4.130; why it stays in C# is in
/// <see cref="ForecastingRules"/>).</summary>
public static class ForecastingBuiltIns
{
    public static IReadOnlyList<PackBuiltIn> All { get; } =
    [
        new(ForecastingPack.PackId, ForecastingHandlerNames.Resolve, PackBuiltInKind.Handler, "Check the resolution",
            "Checks once a day, for up to 400 days, whether the market has resolved; then it stores the resolution (yes, no or "
            + "void) and records the desk's, the market's and each forecaster's Brier score. A run whose snapshot was vetoed "
            + "completes at once, with no request to Polymarket, no outcome and no resolution.",
            ["market", "consensus", "forecast_request"], ["Polymarket"]),
    ];
}
