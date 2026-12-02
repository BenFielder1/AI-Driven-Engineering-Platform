using System.Globalization;
using static Tevrin.Pack.Markets.MarketsJson;

namespace Tevrin.Pack.Markets;

/// <summary>
/// FR-422, §4.97: the pure snapshot rules. From the daily bars up to the run's start (at most <see cref="MaxBars"/>,
/// requested over <see cref="LookbackDays"/> calendar days): <c>lastClose</c> and <c>asOf</c> from the last bar;
/// <c>sma20</c> and <c>sma50</c> (null with fewer bars) to 2 places; <c>vol20</c>, the sample standard deviation of the
/// last 20 daily log returns × √252 × 100, to 1 place (null with fewer than 21 bars); <c>high52w</c> and <c>low52w</c>
/// over the bars' highs and lows; <c>pctFromSma20</c>, <c>pctFromSma50</c>, <c>pctFrom52wHigh</c> and <c>return20d</c>
/// (the last close against the close 19 bars before it, as §4.97's example) as percentages to 1 place; and the last
/// <see cref="KeptBars"/> bars. Rounding is half away from zero.
/// </summary>
public static class PriceSnapshotRules
{
    public const int MaxBars = 252;

    public const int LookbackDays = 380;

    public const int KeptBars = 60;

    /// <summary>§4.97 U3: the fewest bars the desk researches.</summary>
    public const int MinBars = 20;

    /// <summary>The numeric fields a <c>price:&lt;field&gt;</c> ref may cite (§4.98), in stored order.</summary>
    public static IReadOnlyList<string> NumericFields { get; } =
    [
        "lastClose", "sma20", "sma50", "vol20", "high52w", "low52w", "pctFromSma20", "pctFromSma50", "pctFrom52wHigh", "return20d", "barCount",
    ];

    /// <summary>D-0.9.0-30: a daily bar counts once its session is over: from 21:00 UTC on its date (US markets close at
    /// 16:00 New York time, 20:00 or 21:00 UTC), so a session still trading is never an entry or a graded close.</summary>
    public static readonly TimeOnly SessionClosedUtc = new(21, 0);

    /// <summary>Whether the bar dated <paramref name="date"/> is a finished session at <paramref name="at"/>.</summary>
    public static bool IsComplete(DateOnly date, DateTimeOffset at) =>
        at.UtcDateTime >= date.ToDateTime(SessionClosedUtc, DateTimeKind.Utc);

    /// <summary>The <c>price_snapshot</c> artifact for <paramref name="asset"/>, from the <paramref name="bars"/> that are
    /// finished sessions at <paramref name="runStart"/> (<see cref="IsComplete"/>; the newest <see cref="MaxBars"/>).</summary>
    public static string SnapshotJson(MarketAsset asset, IEnumerable<DailyBar> bars, DateTimeOffset runStart)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(bars);
        var used = bars.Where(b => IsComplete(b.Date, runStart)).OrderBy(b => b.Date).ToList();
        used = used.Skip(Math.Max(0, used.Count - MaxBars)).ToList();
        var closes = used.Select(b => b.Close).ToList();
        decimal? last = closes.Count > 0 ? closes[^1] : null;
        var sma20 = Mean(closes, 20);
        var sma50 = Mean(closes, 50);
        decimal? high = used.Count > 0 ? used.Max(b => b.High) : null;
        decimal? low = used.Count > 0 ? used.Min(b => b.Low) : null;
        return Write(w =>
        {
            w.WriteStartObject("asset");
            w.WriteString("symbol", asset.Symbol);
            w.WriteString("name", asset.Name);
            w.WriteString("exchange", asset.Exchange);
            w.WriteString("class", asset.Class);
            w.WriteBoolean("tradable", asset.Tradable);
            w.WriteEndObject();
            if (used.Count > 0)
            {
                w.WriteString("asOf", Date(used[^1].Date));
            }
            else
            {
                w.WriteNull("asOf");
            }

            NumberOrNull(w, "lastClose", last);
            NumberOrNull(w, "sma20", Round(sma20, 2));
            NumberOrNull(w, "sma50", Round(sma50, 2));
            NumberOrNull(w, "vol20", Round(Volatility(closes), 1));
            NumberOrNull(w, "high52w", high);
            NumberOrNull(w, "low52w", low);
            NumberOrNull(w, "pctFromSma20", Round(Pct(last, sma20), 1));
            NumberOrNull(w, "pctFromSma50", Round(Pct(last, sma50), 1));
            NumberOrNull(w, "pctFrom52wHigh", Round(Pct(last, high), 1));
            NumberOrNull(w, "return20d", Round(closes.Count >= MinBars ? Pct(last, closes[^MinBars]) : null, 1));
            w.WriteNumber("barCount", used.Count);
            w.WriteStartArray("bars");
            foreach (var bar in used.Skip(Math.Max(0, used.Count - KeptBars)))
            {
                w.WriteStartObject();
                w.WriteString("date", Date(bar.Date));
                w.WriteNumber("open", bar.Open);
                w.WriteNumber("high", bar.High);
                w.WriteNumber("low", bar.Low);
                w.WriteNumber("close", bar.Close);
                w.WriteNumber("volume", bar.Volume);
                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    /// <summary>§4.97: the <c>markets.universe</c> findings, in rule order; empty when the desk may research the symbol.</summary>
    public static IReadOnlyList<string> Universe(PriceSnapshot snapshot, DeskProfile profile)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(profile);
        var findings = new List<string>();
        var symbol = snapshot.Symbol;
        if (!snapshot.Tradable)
        {
            findings.Add($"U1: {symbol} isn't tradable");
        }
        else if (!string.Equals(snapshot.Class, MarketAsset.UsEquity, StringComparison.Ordinal))
        {
            findings.Add($"U1: {symbol} is {(snapshot.Class.Length == 0 ? "an unknown class" : snapshot.Class)}, not a US equity or ETF");
        }

        if (profile.Restricted.Contains(symbol.ToUpperInvariant(), StringComparer.Ordinal))
        {
            findings.Add($"U2: {symbol} is on the desk's restricted list");
        }

        if (snapshot.BarCount < MinBars)
        {
            findings.Add($"U3: {symbol} has {snapshot.BarCount.ToString(CultureInfo.InvariantCulture)} daily bars; at least {MinBars} are needed");
        }

        return findings;
    }

    private static decimal? Mean(List<decimal> closes, int window) =>
        closes.Count >= window ? closes.Skip(closes.Count - window).Sum() / window : null;

    private static decimal? Pct(decimal? value, decimal? basis) =>
        value is { } v && basis is { } b && b != 0 ? (v / b - 1) * 100 : null;

    private static decimal? Volatility(List<decimal> closes)
    {
        if (closes.Count < MinBars + 1 || closes.Skip(closes.Count - MinBars - 1).Any(c => c <= 0))
        {
            return null;
        }

        var window = closes.Skip(closes.Count - MinBars - 1).Select(c => (double)c).ToList();
        var returns = window.Zip(window.Skip(1), (previous, current) => Math.Log(current / previous)).ToList();
        var mean = returns.Average();
        var variance = returns.Sum(r => (r - mean) * (r - mean)) / (returns.Count - 1);
        return (decimal)(Math.Sqrt(variance) * Math.Sqrt(252) * 100);
    }

    /// <summary>§4.97, §4.100: rounded half away from zero to <paramref name="places"/>.</summary>
    public static decimal? Round(decimal? value, int places) =>
        value is { } v ? Math.Round(v, places, MidpointRounding.AwayFromZero) : null;
}
