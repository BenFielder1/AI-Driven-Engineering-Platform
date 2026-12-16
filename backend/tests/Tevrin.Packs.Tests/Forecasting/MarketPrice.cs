using static Tevrin.Packs.Forecasting.ForecastingJson;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>§4.93 <c>market_price</c>: the Yes price the run read. FR-518 (1.0.0 M98): 0.9.0's reader, moved here from the
/// pack unchanged; only the tests read it since <c>combine</c> became a rule (which declares <c>market_price</c>).</summary>
internal sealed record MarketPrice(decimal YesPrice)
{
    public static MarketPrice Read(string? json)
    {
        using var document = Parse(json, ForecastingArtifacts.MarketPrice);
        return new MarketPrice(Num(document.RootElement, "yesPrice")
            ?? throw new FormatException($"{ForecastingArtifacts.MarketPrice} has no yesPrice."));
    }
}
