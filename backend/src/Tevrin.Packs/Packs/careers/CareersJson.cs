using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tevrin.Packs.Careers;

/// <summary>
/// Reads and writes the careers JSON artifacts. Reading is tolerant (a missing field is empty), because the artifacts are
/// schema-checked when stored; content that isn't a JSON object throws <see cref="FormatException"/> naming the artifact.
/// Writing is deterministic: properties in a fixed order, numbers in invariant form, <c>\n</c> line endings.
/// </summary>
public static class CareersJson
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        IndentSize = 2,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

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

    /// <summary>The object as indented JSON (2 spaces, <c>\n</c>), the bytes the same for the same values.</summary>
    public static string Write(JsonObject value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.ToJsonString(WriteOptions);
    }

    /// <summary>A string property, or <c>null</c> when it's absent, not a string or blank.</summary>
    public static string? Str(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString())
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

    /// <summary>A metric as text: a string as given, a number in invariant form.</summary>
    public static string? MetricText(JsonElement metric) => metric.ValueKind switch
    {
        JsonValueKind.String => metric.GetString(),
        JsonValueKind.Number => metric.GetRawText(),
        _ => null,
    };

    /// <summary>A value as invariant text (for messages).</summary>
    public static string Invariant(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
