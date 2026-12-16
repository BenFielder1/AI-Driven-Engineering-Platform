using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Tevrin.Packs.Markets;

/// <summary>
/// Reads and writes the markets JSON artifacts. Reading is tolerant (a missing field is empty), because the artifacts are
/// schema-checked when stored; content that isn't a JSON object throws <see cref="FormatException"/> naming the artifact.
/// Writing is compact, with readable text (no HTML escaping: it's stored, never served).
/// </summary>
public static class MarketsJson
{
    /// <summary>Parses <paramref name="json"/> as <paramref name="artifact"/>; the caller disposes the document.</summary>
    public static JsonDocument Parse(string? json, string artifact)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException($"{artifact} is empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException($"{artifact} is not valid JSON: {e.Message}", e);
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new FormatException($"{artifact} is not a JSON object.");
        }

        return document;
    }

    /// <summary>A string property as given, or <c>null</c> when it's absent or not a string.</summary>
    public static string? Str(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>A number property, or <c>null</c>.</summary>
    public static decimal? Num(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDecimal(out var number)
            ? number
            : null;

    /// <summary>A boolean property, or <c>false</c>.</summary>
    public static bool Bool(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>An array property's elements (empty when absent or not an array).</summary>
    public static IReadOnlyList<JsonElement> Arr(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray()]
            : [];

    /// <summary>An object property, or <c>default</c> (<see cref="JsonValueKind.Undefined"/>).</summary>
    public static JsonElement Obj(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : default;

    /// <summary>An array property's string items (other items are skipped).</summary>
    public static IReadOnlyList<string> Strings(JsonElement element, string property) =>
        [.. Arr(element, property).Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString() ?? string.Empty)];

    /// <summary>One JSON object, written compactly with readable text.</summary>
    public static string Write(Action<Utf8JsonWriter> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A nullable number, written as <c>null</c> when absent.</summary>
    public static void NumberOrNull(Utf8JsonWriter writer, string property, decimal? value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } number)
        {
            writer.WriteNumber(property, number);
        }
        else
        {
            writer.WriteNull(property);
        }
    }

    /// <summary>A date as stored: <c>yyyy-MM-dd</c>.</summary>
    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A stored date (<c>yyyy-MM-dd</c>), or <c>null</c>.</summary>
    public static DateOnly? ReadDate(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>A number in a message: invariant, without trailing zeros (<c>8</c>, <c>2.5</c>).</summary>
    public static string Show(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);
}
