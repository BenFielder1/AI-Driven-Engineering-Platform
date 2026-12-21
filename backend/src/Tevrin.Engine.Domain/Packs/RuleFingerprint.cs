using System.Globalization;
using System.Text.Json;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-624 (1.1.0): a rule definition's fingerprint, the same for every spelling of the same JSON value: object keys
/// sorted, no insignificant whitespace, strings decoded, and numbers by value (<c>1e2</c>, <c>100</c> and <c>100.0</c> are
/// one number). A definition read back from <c>jsonb</c>, which rewrites numbers and escapes, keeps its fingerprint.
/// Text that isn't JSON, or that JSON can't read as text (an unpaired surrogate), is its own fingerprint.
/// </summary>
public static class RuleFingerprint
{
    public static string Of(string definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        try
        {
            using var document = JsonDocument.Parse(definition);
            return CanonicalJson.Write(Normalised(document.RootElement));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return definition;
        }
    }

    private static object? Normalised(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => ObjectOf(element),
        JsonValueKind.Array => element.EnumerateArray().Select(Normalised).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => new CanonicalJson.Raw(NumberOf(element)),
        JsonValueKind.True => new CanonicalJson.Raw("true"),
        JsonValueKind.False => new CanonicalJson.Raw("false"),
        _ => null,
    };

    private static CanonicalJson.Obj ObjectOf(JsonElement element)
    {
        var obj = new CanonicalJson.Obj();
        foreach (var property in element.EnumerateObject())
        {
            obj[property.Name] = Normalised(property.Value); // a repeated key keeps its last value, as jsonb does
        }

        return obj;
    }

    /// <summary>A number by value: a decimal with no trailing zeros when it fits, else its shortest round-trip double.</summary>
    private static string NumberOf(JsonElement element)
    {
        var text = element.GetRawText();
        if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return (value / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number.ToString("R", CultureInfo.InvariantCulture)
            : text;
    }
}
