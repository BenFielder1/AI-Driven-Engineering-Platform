using System.Globalization;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>
/// 0.9.0's decimal rules of the forecasting pack, moved here unchanged (1.1.0, FR-621) once the units that used them became
/// rules: the parity oracles (<see cref="CalibrationStatsRules"/>, the O1–O3 oracle) still compute 0.9.0's values with them.
/// </summary>
internal static class ForecastingNumbers
{
    /// <summary><paramref name="value"/> rounded half up to <paramref name="places"/>, keeping that many places (so
    /// <c>0.16</c> to 3 places is <c>0.160</c>, and is written so).</summary>
    public static decimal Round(decimal value, int places)
    {
        var rounded = decimal.Round(value, places, MidpointRounding.AwayFromZero);
        return rounded + new decimal(0, 0, 0, false, (byte)places);
    }

    /// <summary>A score from the engine (a <see cref="double"/>) as a decimal, to the 15 significant digits a double
    /// carries, so <c>0.16000000000000003</c> is <c>0.16</c> (0.9.0's G15).</summary>
    public static decimal FromScore(double value) => decimal.Parse(value.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>A UTC timestamp as stored in the artifacts (<c>2026-12-02T10:00:00Z</c>).</summary>
    public static string Timestamp(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
