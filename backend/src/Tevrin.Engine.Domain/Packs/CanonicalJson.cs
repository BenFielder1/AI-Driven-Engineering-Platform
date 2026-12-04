using System.Globalization;
using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Artifacts;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// §4.104: the canonical JSON writer of pack snapshots, with the same rules as the definition hash (FR-277,
/// <c>DefinitionHash</c>): object keys sorted (ordinal), no insignificant whitespace, line endings normalised to LF, and
/// in strings only <c>"</c>, <c>\</c> and U+0000–U+001F escaped (always <c>\u00xx</c>, lower-case hex); every other code
/// point is written as is. The bytes therefore don't depend on a JSON library's escaping.
/// <para>
/// Values: <c>null</c>, <see cref="string"/>, <see cref="int"/>, <see cref="bool"/>, <see cref="Obj"/>,
/// <see cref="List{T}"/> of values, <see cref="JsonElement"/> (stored JSON such as a schema: objects re-sorted, numbers
/// as their source text: stored JSON is plain decimal with distinct keys, <see cref="StoredJson"/>, so it reads back from
/// <c>jsonb</c> to the same text) and <see cref="Raw"/> (already canonical JSON, written verbatim).
/// </para>
/// </summary>
internal static class CanonicalJson
{
    /// <summary>A JSON object; the writer sorts its keys.</summary>
    internal sealed class Obj : Dictionary<string, object?>
    {
        public Obj()
            : base(StringComparer.Ordinal)
        {
        }
    }

    /// <summary>JSON text that is already canonical (a definition's canonical JSON), written as is.</summary>
    internal sealed record Raw(string Json);

    public static string Write(object? value)
    {
        var json = new StringBuilder();
        Write(json, value);
        return json.ToString();
    }

    /// <summary>Stored JSON text as a value: the parsed element when it parses, else the text as a string, else
    /// <c>null</c>.</summary>
    public static object? Parsed(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static void Write(StringBuilder json, object? value)
    {
        switch (value)
        {
            case null:
                json.Append("null");
                break;
            case string text:
                WriteString(json, text);
                break;
            case int number:
                json.Append(number.ToString(CultureInfo.InvariantCulture));
                break;
            case bool flag:
                json.Append(flag ? "true" : "false");
                break;
            case Raw raw:
                json.Append(raw.Json);
                break;
            case Obj obj:
                WriteObject(json, obj.Select(p => (p.Key, (object?)p.Value)));
                break;
            case List<object?> list:
                WriteArray(json, list);
                break;
            case JsonElement element:
                WriteElement(json, element);
                break;
            default:
                throw new InvalidOperationException($"Unexpected canonical value {value.GetType().Name}.");
        }
    }

    private static void WriteObject(StringBuilder json, IEnumerable<(string Key, object? Value)> pairs)
    {
        json.Append('{');
        var first = true;
        foreach (var (key, value) in pairs.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!first)
            {
                json.Append(',');
            }

            first = false;
            WriteString(json, key);
            json.Append(':');
            Write(json, value);
        }

        json.Append('}');
    }

    private static void WriteArray(StringBuilder json, IEnumerable<object?> items)
    {
        json.Append('[');
        var first = true;
        foreach (var item in items)
        {
            if (!first)
            {
                json.Append(',');
            }

            first = false;
            Write(json, item);
        }

        json.Append(']');
    }

    private static void WriteElement(StringBuilder json, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(json, element.EnumerateObject().Select(p => (p.Name, (object?)p.Value)));
                break;
            case JsonValueKind.Array:
                WriteArray(json, element.EnumerateArray().Select(e => (object?)e));
                break;
            case JsonValueKind.String:
                WriteString(json, element.GetString()!);
                break;
            case JsonValueKind.Number:
                json.Append(element.GetRawText());
                break;
            case JsonValueKind.True:
                json.Append("true");
                break;
            case JsonValueKind.False:
                json.Append("false");
                break;
            default:
                json.Append("null");
                break;
        }
    }

    private static void WriteString(StringBuilder json, string text)
    {
        json.Append('"');
        foreach (var c in ContentHash.NormaliseLineEndings(text))
        {
            switch (c)
            {
                case '"':
                    json.Append(@"\""");
                    break;
                case '\\':
                    json.Append(@"\\");
                    break;
                case < ' ':
                    json.Append(@"\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                    break;
                default:
                    json.Append(c);
                    break;
            }
        }

        json.Append('"');
    }
}
