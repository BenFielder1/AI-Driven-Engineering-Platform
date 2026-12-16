using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Infrastructure.MarketData.Polymarket;

/// <summary>
/// FR-408: maps Polymarket's market data JSON (the Gamma API's market and event objects) to <see cref="PredictionMarket"/>.
/// Gamma sends <c>outcomes</c> and <c>outcomePrices</c> as JSON-encoded string arrays (<c>"[\"Yes\", \"No\"]"</c>), and
/// numbers sometimes as strings, so both forms are read. A closed binary market's resolution comes from its settled
/// prices: Yes 1 / No 0 is <c>yes</c>, 0 / 1 is <c>no</c>, 0.5 / 0.5 is <c>void</c>; anything else (or a UMA status other
/// than <c>resolved</c>) isn't settled yet. Shape problems throw <see cref="FormatException"/>.
/// </summary>
public static class PolymarketJson
{
    /// <summary>A Gamma market object.</summary>
    public static PredictionMarket Market(JsonElement market, string? eventSlug = null, int? eventMarkets = null)
    {
        if (market.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("the market isn't a JSON object.");
        }

        var slug = Text(market, "slug") ?? throw new FormatException("the market has no slug.");
        var outcomes = StringList(market, "outcomes");
        var prices = StringList(market, "outcomePrices").Select(Decimal).ToList();
        var closed = Bool(market, "closed");
        return new PredictionMarket(
            slug,
            Text(market, "question") ?? string.Empty,
            Text(market, "description") ?? string.Empty,
            Date(market, "endDate") ?? Date(market, "endDateIso"),
            outcomes,
            PriceOf(outcomes, prices, "Yes"),
            Number(market, "volumeNum") ?? Number(market, "volume"),
            closed,
            closed ? Resolution(market, outcomes, prices) : null)
        {
            EventSlug = eventSlug,
            EventMarkets = eventMarkets,
        };
    }

    /// <summary>
    /// A Gamma event object: its only market (as <see cref="Market"/>), or, when it has several, the event itself with no
    /// outcomes and <see cref="PredictionMarket.EventMarkets"/> set, so the snapshot vetoes it (§4.93 O2). An event with
    /// no markets is <c>null</c> (not found).
    /// </summary>
    public static PredictionMarket? Event(JsonElement @event)
    {
        if (@event.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("the event isn't a JSON object.");
        }

        var slug = Text(@event, "slug") ?? throw new FormatException("the event has no slug.");
        var markets = @event.TryGetProperty("markets", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToList() : [];
        return markets.Count switch
        {
            0 => null,
            1 => Market(markets[0], slug, 1),
            var count => new PredictionMarket(
                slug,
                Text(@event, "title") ?? string.Empty,
                Text(@event, "description") ?? string.Empty,
                Date(@event, "endDate"),
                [],
                null,
                Number(@event, "volume"),
                Bool(@event, "closed"),
                null)
            {
                EventSlug = slug,
                EventMarkets = count,
            },
        };
    }

    private static MarketResolution? Resolution(JsonElement market, IReadOnlyList<string> outcomes, IReadOnlyList<decimal?> prices)
    {
        if (Text(market, "umaResolutionStatus") is { } status && !string.Equals(status, "resolved", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return (PriceOf(outcomes, prices, "Yes"), PriceOf(outcomes, prices, "No")) switch
        {
            (1m, 0m) => MarketResolution.Yes,
            (0m, 1m) => MarketResolution.No,
            (0.5m, 0.5m) => MarketResolution.Void,
            _ => null,
        };
    }

    private static decimal? PriceOf(IReadOnlyList<string> outcomes, IReadOnlyList<decimal?> prices, string outcome)
    {
        for (var i = 0; i < outcomes.Count && i < prices.Count; i++)
        {
            if (string.Equals(outcomes[i], outcome, StringComparison.Ordinal))
            {
                return prices[i];
            }
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static decimal? Number(JsonElement element, string name) =>
        !element.TryGetProperty(name, out var value) ? null
        : value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) ? number
        : value.ValueKind == JsonValueKind.String ? Decimal(value.GetString())
        : null;

    private static decimal? Decimal(string? text) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static DateTimeOffset? Date(JsonElement element, string name) =>
        Text(element, name) is { } text
        && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;

    /// <summary>A string array, given as an array or as a JSON-encoded string of one (Gamma's form).</summary>
    private static List<string> StringList(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return [];
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            try
            {
                using var inner = JsonDocument.Parse(value.GetString() ?? "[]");
                return Strings(inner.RootElement, name);
            }
            catch (JsonException e)
            {
                throw new FormatException($"the market's {name} isn't a JSON array.", e);
            }
        }

        return Strings(value, name);
    }

    private static List<string> Strings(JsonElement array, string name) =>
        array.ValueKind == JsonValueKind.Array
            ? [.. array.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : e.GetRawText())]
            : throw new FormatException($"the market's {name} isn't an array.");
}
