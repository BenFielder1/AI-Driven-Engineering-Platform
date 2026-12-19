using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>The typed field reader of <see cref="PackImportReader"/>.</summary>
public static partial class PackImportReader
{
    /// <summary>Reads typed fields of a pack file's YAML or JSON, recording each problem at the file.</summary>
    private sealed class Fields
    {
        private readonly string _path;
        private readonly List<PackImportProblem> _problems;
        private readonly int _start;

        public Fields(string path, List<PackImportProblem> problems)
        {
            _path = path;
            _problems = problems;
            _start = problems.Count;
        }

        public bool Failed => _problems.Count > _start;

        public void Problem(string? field, string message) =>
            _problems.Add(new PackImportProblem(_path, field is null ? message : $"{field}: {message}"));

        public JsonElement? Mapping(string yaml, bool allowEmpty)
        {
            if (allowEmpty && string.IsNullOrWhiteSpace(yaml))
            {
                using var empty = JsonDocument.Parse("{}");
                return empty.RootElement.Clone();
            }

            var (root, problem) = PackYaml.Read(yaml);
            if (problem is not null)
            {
                Problem(null, problem);
                return null;
            }

            if (root is not { ValueKind: JsonValueKind.Object } map)
            {
                Problem(null, "The YAML must be a mapping.");
                return null;
            }

            return map;
        }

        public void Known(JsonElement obj, string? at, params string[] names)
        {
            foreach (var property in obj.EnumerateObject().Where(p => !names.Contains(p.Name, StringComparer.Ordinal)))
            {
                Problem(Join(at, property.Name), $"'{property.Name}' isn't a setting here.");
            }
        }

        public IEnumerable<(string Key, JsonElement Entry)> Entries(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                yield break;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                Problem(name, "Give a mapping by key.");
                yield break;
            }

            foreach (var property in value.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    yield return (property.Name, property.Value);
                }
                else
                {
                    Problem($"{name}.{property.Name}", "Give a mapping of settings.");
                }
            }
        }

        /// <summary>A text field: a string, or a number or boolean as written.</summary>
        public string? Text(JsonElement obj, string name, string? at = null)
        {
            if (!obj.TryGetProperty(name, out var value))
            {
                return null;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.Null:
                    return null;
                case JsonValueKind.String:
                    return value.GetString();
                case JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                    return value.GetRawText();
                default:
                    Problem(Join(at, name), "Give text.");
                    return null;
            }
        }

        public IReadOnlyList<string>? TextList(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
            {
                Problem(name, "Give a list of keys.");
                return null;
            }

            return [.. value.EnumerateArray().Select(v => v.GetString()!)];
        }

        public int? Int(JsonElement obj, string name, int min, int max)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Number
                || !int.TryParse(value.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                || number < min || number > max)
            {
                Problem(name, $"Give a whole number of at least {min}.");
                return null;
            }

            return number;
        }

        public bool? Bool(JsonElement obj, string name, string at)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.GetBoolean();
            }

            Problem(Join(at, name), "Give true or false.");
            return null;
        }

        public TEnum Enum<TEnum>(JsonElement obj, string name, string at, TEnum fallback, bool required = false)
            where TEnum : struct, Enum
        {
            var text = Text(obj, name, at);
            if (text is null)
            {
                if (required)
                {
                    Problem(Join(at, name), $"'{name}' is required: {string.Join(", ", EnumStrings.Values<TEnum>())}.");
                }

                return fallback;
            }

            if (EnumStrings.TryParse<TEnum>(text, out var value))
            {
                return value;
            }

            Problem(Join(at, name), $"Use one of {string.Join(", ", EnumStrings.Values<TEnum>())}.");
            return fallback;
        }

        private static string Join(string? at, string name) => at is null ? name : $"{at}.{name}";
    }
}
