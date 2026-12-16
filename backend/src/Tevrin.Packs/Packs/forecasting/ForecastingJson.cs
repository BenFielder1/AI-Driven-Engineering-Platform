using System.Text.Json;

namespace Tevrin.Packs.Forecasting;

/// <summary>
/// Reads the forecasting JSON artifacts. Reading is tolerant (a missing field is empty), because the artifacts are
/// schema-checked when stored; content that isn't a JSON object throws <see cref="FormatException"/> naming the artifact.
/// </summary>
public static class ForecastingJson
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

    /// <summary>A string property as given (not trimmed), or <c>null</c> when it's absent or not a string.</summary>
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
}
