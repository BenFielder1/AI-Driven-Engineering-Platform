using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Tevrin.Engine.Runtime.MarketData;

namespace Tevrin.Packs.Forecasting;

/// <summary>
/// FR-411, FR-415, §4.93: what the resolve check writes. 1.1.0 (FR-621): the <c>market</c> and <c>market_price</c>
/// artifacts are written by the <c>market-snapshot</c> and <c>market-price</c> computations, so only the resolution's
/// stored form and the JSON writer stay here.
/// </summary>
public static class MarketSnapshotRules
{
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
