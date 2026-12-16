using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Forecasting;

/// <summary>
/// FR-411, §4.93: the pure snapshot rules. <see cref="MarketJson"/> is the <c>market</c> artifact (question, rules and
/// dates, never a price); <see cref="PriceJson"/> is <c>market_price</c>. The O1–O3 veto on it is the <c>market-open</c>
/// rule (1.0.0, FR-518; was <c>forecasting.market-open</c>).
/// </summary>
public static class MarketSnapshotRules
{
    /// <summary>The <c>market</c> artifact: <c>{ slug, question, rules, endDate, outcomes, closed, resolution }</c>, plus
    /// <c>eventSlug</c> and <c>eventMarkets</c> when the market was found through an event. No price.</summary>
    public static string MarketJson(PredictionMarket market)
    {
        ArgumentNullException.ThrowIfNull(market);
        return Write(w =>
        {
            w.WriteString("slug", market.Slug);
            w.WriteString("question", market.Question);
            w.WriteString("rules", market.Rules);
            if (market.EndDate is { } end)
            {
                w.WriteString("endDate", ForecastingNumbers.Timestamp(end));
            }
            else
            {
                w.WriteNull("endDate");
            }

            w.WriteStartArray("outcomes");
            foreach (var outcome in market.Outcomes)
            {
                w.WriteStringValue(outcome);
            }

            w.WriteEndArray();
            w.WriteBoolean("closed", market.Closed);
            if (Wire(market.Resolution) is { } resolution)
            {
                w.WriteString("resolution", resolution);
            }
            else
            {
                w.WriteNull("resolution");
            }

            if (market.EventSlug is { } eventSlug)
            {
                w.WriteString("eventSlug", eventSlug);
            }

            if (market.EventMarkets is { } markets)
            {
                w.WriteNumber("eventMarkets", markets);
            }
        });
    }

    /// <summary>The <c>market_price</c> artifact: <c>{ yesPrice, volume, fetchedAt }</c>.</summary>
    /// <exception cref="FormatException">The market has no Yes price (it isn't binary).</exception>
    public static string PriceJson(PredictionMarket market, DateTimeOffset fetchedAt)
    {
        ArgumentNullException.ThrowIfNull(market);
        var yes = market.YesPrice ?? throw new FormatException($"market {market.Slug} has no Yes price.");
        return Write(w =>
        {
            w.WriteNumber("yesPrice", yes);
            if (market.Volume is { } volume)
            {
                w.WriteNumber("volume", volume);
            }
            else
            {
                w.WriteNull("volume");
            }

            w.WriteString("fetchedAt", ForecastingNumbers.Timestamp(fetchedAt));
        });
    }

    /// <summary>The stored form of a resolution (<c>yes</c>, <c>no</c>, <c>void</c>), or <c>null</c>.</summary>
    public static string? Wire(MarketResolution? resolution) => resolution switch
    {
        MarketResolution.Yes => "yes",
        MarketResolution.No => "no",
        MarketResolution.Void => "void",
        _ => null,
    };

    /// <summary>One JSON object, written compactly with readable text (no HTML escaping: it's stored, never served).</summary>
    internal static string Write(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

}
