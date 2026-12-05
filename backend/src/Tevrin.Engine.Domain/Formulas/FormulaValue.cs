using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>The kind of a <see cref="FormulaValue"/> (§4.117).</summary>
public enum FormulaValueKind
{
    Null,
    Boolean,
    Number,
    Text,
    List,
    Map,
}

/// <summary>
/// FR-510, §4.117: a formula value: <c>null</c>, a boolean, a number (a <see cref="decimal"/>, never a double), a string, a
/// list or a map (keys in insertion order). Values compare by value (<see cref="Equals(object?)"/>): numbers by their
/// decimal value (<c>1.0</c> equals <c>1</c>), lists item by item, maps by their entries in any order. JSON numbers are read
/// as decimals; a number a decimal can't hold is a <see cref="FormatException"/>.
/// </summary>
public abstract class FormulaValue : IEquatable<FormulaValue>
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private protected FormulaValue(long nodes, long estimatedBytes)
    {
        Nodes = nodes;
        EstimatedBytes = estimatedBytes;
    }

    public static FormulaValue Null { get; } = new FormulaNull();

    public static FormulaValue True { get; } = new FormulaBoolean(true);

    public static FormulaValue False { get; } = new FormulaBoolean(false);

    public abstract FormulaValueKind Kind { get; }

    /// <summary>FR-521: the logical number of values in this one (1 for a scalar; a list or map counts itself and every
    /// value it holds, a shared value once per place it appears), computed when the value is built. Saturates.</summary>
    public long Nodes { get; }

    /// <summary>FR-521: an estimate of the value's compact JSON size in bytes (every place a shared value appears counts),
    /// computed when the value is built, so a value too large to write is caught before anything walks it. Saturates.</summary>
    public long EstimatedBytes { get; }

    /// <summary>The kind as formula messages name it: <c>null</c>, <c>boolean</c>, <c>number</c>, <c>string</c>,
    /// <c>list</c> or <c>map</c>.</summary>
    public string KindName => Kind switch
    {
        FormulaValueKind.Null => "null",
        FormulaValueKind.Boolean => "boolean",
        FormulaValueKind.Number => "number",
        FormulaValueKind.Text => "string",
        FormulaValueKind.List => "list",
        _ => "map",
    };

    public static FormulaValue FromBoolean(bool value) => value ? True : False;

    public static FormulaValue FromNumber(decimal value) => new FormulaNumber(value);

    public static FormulaValue FromText(string? value) => value is null ? Null : new FormulaString(value);

    public static FormulaValue FromList(IEnumerable<FormulaValue> items) => new FormulaList([.. items]);

    /// <summary>A map from <paramref name="entries"/>, in order; a repeated key keeps its first position and its last value.</summary>
    public static FormulaValue FromMap(IEnumerable<KeyValuePair<string, FormulaValue>> entries) => new FormulaMap(entries);

    /// <summary>The value of a JSON text. Throws <see cref="FormatException"/> when it isn't JSON or holds a number a decimal
    /// can't hold.</summary>
    public static FormulaValue FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = FormulaLimits.MaxJsonDepth });
            return FromJson(document.RootElement);
        }
        catch (JsonException e)
        {
            throw new FormatException("The value isn't valid JSON: " + e.Message, e);
        }
    }

    /// <summary>The value of a JSON element (numbers as decimals).</summary>
    public static FormulaValue FromJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => Null,
        JsonValueKind.True => True,
        JsonValueKind.False => False,
        JsonValueKind.Number => new FormulaNumber(ReadNumber(element.GetRawText())),
        JsonValueKind.String => new FormulaString(element.GetString() ?? string.Empty),
        JsonValueKind.Array => new FormulaList([.. element.EnumerateArray().Select(FromJson)]),
        _ => new FormulaMap(element.EnumerateObject().Select(p => new KeyValuePair<string, FormulaValue>(p.Name, FromJson(p.Value)))),
    };

    /// <summary>The value of a JSON node (<c>null</c> is <see cref="Null"/>; numbers as decimals).</summary>
    public static FormulaValue FromJson(JsonNode? node) => node switch
    {
        null => Null,
        JsonArray array => new FormulaList([.. array.Select(FromJson)]),
        JsonObject obj => new FormulaMap(obj.Select(p => new KeyValuePair<string, FormulaValue>(p.Key, FromJson(p.Value)))),
        _ => node.GetValueKind() switch
        {
            JsonValueKind.True => True,
            JsonValueKind.False => False,
            JsonValueKind.Number => new FormulaNumber(ReadNumber(node.ToJsonString())),
            JsonValueKind.String => new FormulaString(node.GetValue<string>()),
            _ => Null,
        },
    };

    /// <summary>The value as a JSON node (<c>null</c> for <see cref="Null"/>); numbers keep their written scale, so
    /// <c>fixed(0.25, 3)</c> is written <c>0.250</c>.</summary>
    public abstract JsonNode? ToJsonNode();

    /// <summary>The value as compact JSON.</summary>
    public string ToJsonString() => Encoding.UTF8.GetString(ToJsonBytes());

    internal static long Add(long a, long b) => a > long.MaxValue - b ? long.MaxValue : a + b;

    /// <summary>The value as compact UTF-8 JSON.</summary>
    public byte[] ToJsonBytes()
    {
        return ToJsonBytes(int.MaxValue) ?? throw new InvalidOperationException("The value is too large to write.");
    }

    /// <summary>FR-521: the value as compact UTF-8 JSON, or <c>null</c> as soon as it passes <paramref name="maxBytes"/>
    /// (the writer stops there, so a huge value costs at most about <paramref name="maxBytes"/> of work).</summary>
    public byte[]? ToJsonBytes(int maxBytes)
    {
        if (EstimatedBytes > maxBytes && maxBytes < int.MaxValue)
        {
            return null;
        }

        var buffer = new CappedBufferWriter(maxBytes);
        try
        {
            using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            {
                Write(writer);
            }

            return buffer.WrittenCount > maxBytes ? null : buffer.WrittenSpan.ToArray();
        }
        catch (CappedBufferWriter.FullException)
        {
            return null;
        }
    }

    /// <summary>The value as compact JSON (strings quoted).</summary>
    public override string ToString() => ToJsonString();

    public abstract bool Equals(FormulaValue? other);

    public override bool Equals(object? obj) => obj is FormulaValue other && Equals(other);

    public abstract override int GetHashCode();

    internal abstract void Write(Utf8JsonWriter writer);

    private static decimal ReadNumber(string raw) =>
        decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new FormatException($"The number {raw} is out of range.");
}

/// <summary>The formula <c>null</c>.</summary>
public sealed class FormulaNull : FormulaValue
{
    internal FormulaNull()
        : base(1, 4)
    {
    }

    public override FormulaValueKind Kind => FormulaValueKind.Null;

    public override JsonNode? ToJsonNode() => null;

    public override bool Equals(FormulaValue? other) => other is FormulaNull;

    public override int GetHashCode() => 0;

    internal override void Write(Utf8JsonWriter writer) => writer.WriteNullValue();
}

/// <summary>A formula boolean.</summary>
public sealed class FormulaBoolean : FormulaValue
{
    internal FormulaBoolean(bool value)
        : base(1, 5) => Value = value;

    public bool Value { get; }

    public override FormulaValueKind Kind => FormulaValueKind.Boolean;

    public override JsonNode? ToJsonNode() => JsonValue.Create(Value);

    public override bool Equals(FormulaValue? other) => other is FormulaBoolean b && b.Value == Value;

    public override int GetHashCode() => Value ? 1 : 2;

    internal override void Write(Utf8JsonWriter writer) => writer.WriteBooleanValue(Value);
}

/// <summary>A formula number (decimal, 28 significant digits).</summary>
public sealed class FormulaNumber : FormulaValue
{
    internal FormulaNumber(decimal value)
        : base(1, 31) => Value = value;

    public decimal Value { get; }

    public override FormulaValueKind Kind => FormulaValueKind.Number;

    public override JsonNode? ToJsonNode() => JsonValue.Create(Value);

    public override bool Equals(FormulaValue? other) => other is FormulaNumber n && n.Value == Value;

    // decimal's hash is the same for equal values of different scales (1.0 and 1).
    public override int GetHashCode() => Value.GetHashCode();

    internal override void Write(Utf8JsonWriter writer) => writer.WriteNumberValue(Value);
}

/// <summary>A formula string.</summary>
public sealed class FormulaString : FormulaValue
{
    internal FormulaString(string value)
        : base(1, value.Length + 2L) => Value = value;

    public string Value { get; }

    public override FormulaValueKind Kind => FormulaValueKind.Text;

    public override JsonNode? ToJsonNode() => JsonValue.Create(Value);

    public override bool Equals(FormulaValue? other) => other is FormulaString t && string.Equals(t.Value, Value, StringComparison.Ordinal);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    internal override void Write(Utf8JsonWriter writer) => writer.WriteStringValue(Value);
}

/// <summary>A formula list.</summary>
public sealed class FormulaList : FormulaValue
{
    internal FormulaList(FormulaValue[] items)
        : base(Sum(items, v => v.Nodes, 1), Sum(items, v => Add(v.EstimatedBytes, 1), 2)) => Items = items;

    private static long Sum(FormulaValue[] items, Func<FormulaValue, long> size, long start)
    {
        var total = start;
        foreach (var item in items)
        {
            total = Add(total, size(item));
        }

        return total;
    }

    public IReadOnlyList<FormulaValue> Items { get; }

    public override FormulaValueKind Kind => FormulaValueKind.List;

    public override JsonNode? ToJsonNode() => new JsonArray([.. Items.Select(i => i.ToJsonNode())]);

    public override bool Equals(FormulaValue? other) =>
        other is FormulaList l && l.Items.Count == Items.Count && l.Items.SequenceEqual(Items);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in Items)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }

    internal override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartArray();
        foreach (var item in Items)
        {
            item.Write(writer);
        }

        writer.WriteEndArray();
    }
}

/// <summary>A formula map: string keys, in insertion order.</summary>
public sealed class FormulaMap : FormulaValue
{
    private readonly Dictionary<string, FormulaValue> _values = new(StringComparer.Ordinal);

    private readonly List<string> _keys = [];

    internal FormulaMap(IEnumerable<KeyValuePair<string, FormulaValue>> entries)
        : this(entries.ToList())
    {
    }

    private FormulaMap(List<KeyValuePair<string, FormulaValue>> entries)
        : base(
            entries.Aggregate(1L, (total, e) => Add(total, e.Value.Nodes)),
            entries.Aggregate(2L, (total, e) => Add(total, Add(e.Value.EstimatedBytes, e.Key.Length + 4L))))
    {
        foreach (var (key, value) in entries)
        {
            if (!_values.ContainsKey(key))
            {
                _keys.Add(key);
            }

            _values[key] = value;
        }
    }

    public override FormulaValueKind Kind => FormulaValueKind.Map;

    public IReadOnlyList<string> Keys => _keys;

    public int Count => _keys.Count;

    public IEnumerable<KeyValuePair<string, FormulaValue>> Entries => _keys.Select(k => new KeyValuePair<string, FormulaValue>(k, _values[k]));

    /// <summary>The value at <paramref name="key"/>, or <c>null</c> when it's missing.</summary>
    public FormulaValue Get(string key) => _values.TryGetValue(key, out var value) ? value : Null;

    public bool Has(string key) => _values.ContainsKey(key);

    public override JsonNode? ToJsonNode()
    {
        var obj = new JsonObject();
        foreach (var key in _keys)
        {
            obj[key] = _values[key].ToJsonNode();
        }

        return obj;
    }

    public override bool Equals(FormulaValue? other) =>
        other is FormulaMap m && m.Count == Count
        && _keys.All(k => m._values.TryGetValue(k, out var v) && v.Equals(_values[k]));

    public override int GetHashCode()
    {
        // Order-independent: maps with the same entries in another order are equal.
        var hash = 0;
        foreach (var key in _keys)
        {
            hash ^= HashCode.Combine(StringComparer.Ordinal.GetHashCode(key), _values[key]);
        }

        return hash;
    }

    internal override void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        foreach (var key in _keys)
        {
            writer.WritePropertyName(key);
            _values[key].Write(writer);
        }

        writer.WriteEndObject();
    }
}
