using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tevrin.Engine.Runtime.Pipelines;
using YamlDotNet.Core;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// FR-462 (1.0.0): the YAML of pack files (the manifest, agent front matter, flows). Reading goes through the engine's
/// <see cref="SafeYamlReader"/> (no tags, size and alias limits) and gives JSON: plain <c>null</c>/<c>~</c>/empty are
/// <c>null</c>, plain <c>true</c>/<c>false</c> booleans, plain decimals (<c>-?digits[.digits]</c>) numbers with their source
/// text, everything else (quoted or not) a string; a mapping key twice is refused. Writing quotes every string in double
/// quotes with YAML escapes, so any text reads back unchanged.
/// </summary>
public static partial class PackYaml
{
    /// <summary><paramref name="yaml"/> as JSON, or why it can't be read.</summary>
    public static (JsonElement? Value, string? Problem) Read(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        YamlNode root;
        try
        {
            root = SafeYamlReader.Read(yaml);
        }
        catch (YamlRefusedException ex)
        {
            return (null, ex.Message);
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            if (Write(writer, root) is { } problem)
            {
                return (null, problem);
            }
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory, new JsonDocumentOptions { MaxDepth = SafeYamlReader.MaxDepth * 2 });
        return (document.RootElement.Clone(), null);
    }

    /// <summary>Why <paramref name="yaml"/> isn't a YAML document the engine reads, or <c>null</c>.</summary>
    public static string? Problem(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        try
        {
            SafeYamlReader.Read(yaml);
            return null;
        }
        catch (YamlRefusedException ex)
        {
            return ex.Message;
        }
    }

    /// <summary><paramref name="text"/> as a YAML double-quoted scalar.</summary>
    public static string Quote(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var quoted = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\':
                    quoted.Append(@"\\");
                    break;
                case '"':
                    quoted.Append("\\\"");
                    break;
                case '\n':
                    quoted.Append(@"\n");
                    break;
                case '\r':
                    quoted.Append(@"\r");
                    break;
                case '\t':
                    quoted.Append(@"\t");
                    break;
                default:
                    // Control characters, YAML's other line breaks (NEL, LS, PS), the BOM and the non-characters are escaped.
                    if (c < ' ' || (c >= 0x7f && c <= 0x9f) || c == 0x2028 || c == 0x2029 || c == 0xfeff || c == 0xfffe || c == 0xffff)
                    {
                        quoted.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}");
                    }
                    else
                    {
                        quoted.Append(c);
                    }

                    break;
            }
        }

        return quoted.Append('"').ToString();
    }

    /// <summary>A mapping key: plain when it is a simple name, else quoted.</summary>
    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return PlainKey().IsMatch(name) && !IsReservedWord(name) ? name : Quote(name);
    }

    /// <summary>Appends <paramref name="value"/>'s members as a block mapping at <paramref name="indent"/> spaces (arrays of
    /// scalars, and nested arrays and objects inside arrays, in flow style).</summary>
    public static void AppendMapping(StringBuilder yaml, JsonElement value, int indent)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        foreach (var property in value.EnumerateObject())
        {
            yaml.Append(' ', indent).Append(Key(property.Name)).Append(':');
            var item = property.Value;
            switch (item.ValueKind)
            {
                case JsonValueKind.Object when item.EnumerateObject().Any():
                    yaml.Append('\n');
                    AppendMapping(yaml, item, indent + 2);
                    break;
                case JsonValueKind.Array when item.EnumerateArray().Any(e => e.ValueKind is JsonValueKind.Object or JsonValueKind.Array):
                    yaml.Append('\n');
                    foreach (var element in item.EnumerateArray())
                    {
                        yaml.Append(' ', indent + 2).Append("- ").Append(Flow(element)).Append('\n');
                    }

                    break;
                default:
                    yaml.Append(' ').Append(Flow(item)).Append('\n');
                    break;
            }
        }
    }

    /// <summary><paramref name="value"/> in YAML flow style.</summary>
    public static string Flow(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(", ", value.EnumerateObject().Select(p => $"{Key(p.Name)}: {Flow(p.Value)}")) + "}",
        JsonValueKind.Array => "[" + string.Join(", ", value.EnumerateArray().Select(Flow)) + "]",
        JsonValueKind.String => Quote(value.GetString()!),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => "null",
    };

    private static string? Write(Utf8JsonWriter writer, YamlNode node)
    {
        switch (node)
        {
            case YamlMapping mapping:
                writer.WriteStartObject();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (key, value) in mapping.Entries)
                {
                    if (!keys.Add(key.Value))
                    {
                        return $"Line {key.Line}: the key '{key.Value}' appears twice.";
                    }

                    writer.WritePropertyName(key.Value);
                    if (Write(writer, value) is { } problem)
                    {
                        return problem;
                    }
                }

                writer.WriteEndObject();
                return null;
            case YamlSequence sequence:
                writer.WriteStartArray();
                foreach (var item in sequence.Items)
                {
                    if (Write(writer, item) is { } problem)
                    {
                        return problem;
                    }
                }

                writer.WriteEndArray();
                return null;
            case YamlScalar scalar:
                WriteScalar(writer, scalar);
                return null;
            default:
                return "The YAML has a value of an unknown kind.";
        }
    }

    private static void WriteScalar(Utf8JsonWriter writer, YamlScalar scalar)
    {
        if (scalar.Style is ScalarStyle.Plain or ScalarStyle.Any)
        {
            if (scalar.IsNull)
            {
                writer.WriteNullValue();
                return;
            }

            if (scalar.Value is "true" or "True" or "TRUE" or "false" or "False" or "FALSE")
            {
                writer.WriteBooleanValue(scalar.Value[0] is 't' or 'T');
                return;
            }

            if (PlainNumber().IsMatch(scalar.Value))
            {
                writer.WriteRawValue(scalar.Value);
                return;
            }
        }

        writer.WriteStringValue(scalar.Value);
    }

    private static bool IsReservedWord(string name) =>
        name.ToLowerInvariant() is "true" or "false" or "null" or "yes" or "no" or "on" or "off" or "y" or "n";

    [GeneratedRegex(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainNumber();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainKey();
}
