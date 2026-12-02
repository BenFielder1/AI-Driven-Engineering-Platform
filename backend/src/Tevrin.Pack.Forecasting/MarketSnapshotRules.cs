using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Tevrin.Pack.Forecasting;

/// <summary>
/// FR-411, §4.93: the pure snapshot rules. <see cref="MarketJson"/> is the <c>market</c> artifact (question, rules and
/// dates, never a price); <see cref="PriceJson"/> is <c>market_price</c>; <see cref="Open"/> is the
/// <c>forecasting.market-open</c> veto's findings:
/// <list type="bullet">
/// <item>O1: the market is closed;</item>
/// <item>O2: its outcomes aren't exactly <c>["Yes", "No"]</c> (or it's an event with several markets);</item>
/// <item>O3: it ends within 24 hours of the run's start (or has already ended).</item>
/// </list>
/// </summary>
public static class MarketSnapshotRules
{
    /// <summary>§4.93 O3: a market must end more than this after the run's start.</summary>
    public static readonly TimeSpan MinimumHorizon = TimeSpan.FromHours(24);

    /// <summary>§4.93: the outcomes a binary market has, in order.</summary>
    public static IReadOnlyList<string> BinaryOutcomes { get; } = ["Yes", "No"];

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

    /// <summary>The O1–O3 findings for <paramref name="market"/> on a run started at <paramref name="runStart"/>, in rule
    /// order; empty when the market is open, binary and far enough off.</summary>
    public static IReadOnlyList<string> Open(MarketSnapshot market, DateTimeOffset runStart)
    {
        ArgumentNullException.ThrowIfNull(market);
        var findings = new List<string>();
        if (market.Closed)
        {
            findings.Add($"O1: market {market.Slug} is closed");
        }

        if (market.EventMarkets is > 1 and var count)
        {
            findings.Add($"O2: event {market.EventSlug ?? market.Slug} has {Count(count)} markets; give a market slug");
        }
        else if (!market.Outcomes.SequenceEqual(BinaryOutcomes, StringComparer.Ordinal))
        {
            findings.Add($"O2: market {market.Slug} has outcomes [{string.Join(", ", market.Outcomes)}], not [Yes, No]");
        }

        if (market.EndDate is { } end && end - runStart <= MinimumHorizon)
        {
            findings.Add($"O3: market {market.Slug} ends {ForecastingNumbers.Timestamp(end)}, within 24 hours of the run's start");
        }

        return findings;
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

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
