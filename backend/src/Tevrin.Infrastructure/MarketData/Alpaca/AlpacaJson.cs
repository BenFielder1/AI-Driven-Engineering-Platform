using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Infrastructure.MarketData.Alpaca;

/// <summary>
/// FR-419: maps Alpaca's market data JSON to the pack's types. Bars (<c>GET /v2/stocks/{symbol}/bars</c>) are
/// <c>{ bars: [{ t, o, h, l, c, v, … }] | null, symbol, next_page_token }</c>; a daily bar's <c>t</c> is midnight New York
/// time in UTC, so its UTC date is the session's date. An asset (<c>GET /v2/assets/{symbol}</c>) is
/// <c>{ symbol, name, exchange, class, status, tradable, … }</c>; it's tradable when <c>tradable</c> and <c>active</c>.
/// Anything malformed throws <see cref="FormatException"/>.
/// </summary>
public static class AlpacaJson
{
    public static IReadOnlyList<DailyBar> Bars(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("the bars answer isn't an object.");
        }

        if (!root.TryGetProperty("bars", out var bars) || bars.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (bars.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("bars isn't a list.");
        }

        return [.. bars.EnumerateArray().Select(Bar).OrderBy(b => b.Date)];
    }

    public static MarketAsset Asset(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("the asset answer isn't an object.");
        }

        var tradable = root.TryGetProperty("tradable", out var t) && t.ValueKind == JsonValueKind.True;
        var active = string.Equals(Text(root, "status"), "active", StringComparison.Ordinal);
        return new MarketAsset(
            Text(root, "symbol") ?? throw new FormatException("the asset has no symbol."),
            Text(root, "name") ?? string.Empty,
            Text(root, "exchange") ?? string.Empty,
            Text(root, "class") ?? string.Empty,
            tradable && active);
    }

    private static DailyBar Bar(JsonElement bar)
    {
        var time = Text(bar, "t") is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : throw new FormatException("a bar has no time (t).");
        return new DailyBar(DateOnly.FromDateTime(time.UtcDateTime), Number(bar, "o"), Number(bar, "h"), Number(bar, "l"), Number(bar, "c"), Number(bar, "v"));
    }

    private static decimal Number(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)
            ? number
            : throw new FormatException($"a bar has no {property}.");

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
