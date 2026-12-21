using System.Text.Json;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-464, §4.104 (1.0.0): JSON a user pack stores (a template's schema, a flow's settings; from M90/M91 a tool's input
/// schema and imported JSON) must read back from PostgreSQL <c>jsonb</c> to the same canonical text, or a stored
/// version's recomputed content hash wouldn't match and its runs couldn't resolve. <c>jsonb</c> keeps only the last of
/// duplicate keys, prints numbers as <c>numeric</c> does (no exponent: <c>1e3</c> → <c>1000</c>; no negative zero) and
/// can't hold U+0000. Rather than imitate <c>numeric</c>'s printing, such JSON is refused when it is saved (decision
/// D-1.0.0 M89): every number must be plain decimal (<c>-?digits[.digits]</c>, not negative zero), every object's keys
/// distinct, and no string may contain U+0000. Integers and decimals in that form round-trip unchanged, so the canonical
/// writer can keep each number's source text; official definition hashes are untouched.
/// </summary>
public static class StoredJson
{
    /// <summary>Why <paramref name="json"/> can't be stored as is, or <c>null</c> when it can (or isn't JSON: that is
    /// the caller's check).</summary>
    public static string? Problem(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json);
            return Problem(document.RootElement, "$");
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // FR-521: a string or key escaping half a surrogate pair (\uD800) can't be read as text, nor stored in jsonb.
            return "The JSON has a string with an unpaired surrogate escape (such as \\uD800).";
        }
    }

    /// <summary>Whether <paramref name="text"/> can be stored in <c>jsonb</c> (it has no U+0000).</summary>
    public static bool IsStorableText(string? text) => text is null || !text.Contains('\0', StringComparison.Ordinal);

    private static string? Problem(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!keys.Add(property.Name))
                    {
                        return $"{path} has the key '{property.Name}' twice.";
                    }

                    if (!IsStorableText(property.Name))
                    {
                        return $"{path} has a key with a NUL character.";
                    }

                    if (Problem(property.Value, $"{path}.{property.Name}") is { } inner)
                    {
                        return inner;
                    }
                }

                return null;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (Problem(item, $"{path}[{index++}]") is { } inner)
                    {
                        return inner;
                    }
                }

                return null;
            case JsonValueKind.String:
                return IsStorableText(element.GetString()) ? null : $"{path} contains a NUL character.";
            case JsonValueKind.Number:
                return IsPlainDecimal(element.GetRawText())
                    ? null
                    : $"{path}: write the number {element.GetRawText()} as a plain decimal (no exponent, no -0).";
            default:
                return null;
        }
    }

    /// <summary><c>-?digits[.digits]</c> and not negative zero.</summary>
    internal static bool IsPlainDecimal(string number)
    {
        if (number.Contains('e', StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !(number.StartsWith('-') && number.AsSpan(1).TrimStart('0').TrimStart('.').TrimStart('0').IsEmpty);
    }
}
