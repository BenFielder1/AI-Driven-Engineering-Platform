using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>The outcome of parsing a rule: the rule when it has no diagnostics, and every diagnostic.</summary>
public sealed record RuleParseResult(RuleDefinition? Rule, IReadOnlyList<RuleDiagnostic> Diagnostics)
{
    public bool IsValid => Rule is not null && Diagnostics.Count == 0;
}

/// <summary>
/// FR-512, FR-513, §4.119 (1.0.0): reads a rule's definition JSON (the <c>pack_rules.definition</c> column, a snapshot's
/// <c>rules[].definition</c>, or a <c>.rule.yaml</c> file read as JSON) and checks it as when the rule is saved: its shape
/// (<c>DEF_PARSE</c>), its inputs, and every formula (<c>FORMULA_SYNTAX</c>, <c>FORMULA_UNKNOWN_NAME</c>,
/// <c>FORMULA_LIMIT</c>, each with its position). A check rule's definition is
/// <c>{ inputs?: { name: source }, checks: [{ kind, id?, when?, message, …the kind's parameters }] }</c>; <c>key</c> and
/// <c>type</c> may repeat the rule's own. FR-515, FR-516 (M95): a <c>compute</c> or <c>fetch</c> rule is read by
/// <see cref="ReadCompute"/> and <see cref="ReadFetch"/> (§4.120); the rule's <see cref="RuleOrigin"/> decides the official-only
/// fields (FR-517).
/// </summary>
public static partial class RuleParser
{
    /// <summary>The most checks one rule may hold.</summary>
    public const int MaxChecks = Packs.PackLimits.MaxRuleChecks;

    /// <summary>The longest definition, as JSON text (64 KB).</summary>
    public const int MaxDefinitionLength = 64 * 1024;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{0,19}$", RegexOptions.CultureInvariant)]
    private static partial Regex CheckId();

    /// <summary>Parses <paramref name="definitionJson"/> as rule <paramref name="key"/> of <paramref name="type"/>.</summary>
    public static RuleParseResult Parse(string key, UserPackRuleType type, string definitionJson, RuleOrigin origin = RuleOrigin.User)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(definitionJson);
        var max = type == UserPackRuleType.Render ? MaxRenderDefinitionLength : MaxDefinitionLength;
        if (definitionJson.Length > max)
        {
            return Failed(DefinitionErrorCodes.Parse, "$", $"The definition is longer than {max / 1024} KB.");
        }

        try
        {
            using var document = JsonDocument.Parse(definitionJson, new JsonDocumentOptions { MaxDepth = 64 });
            return Parse(key, type, document.RootElement, origin);
        }
        catch (JsonException e)
        {
            return Failed(DefinitionErrorCodes.Parse, "$", "The definition isn't JSON: " + e.Message);
        }
    }

    /// <inheritdoc cref="Parse(string, UserPackRuleType, string, RuleOrigin)"/>
    public static RuleParseResult Parse(string key, UserPackRuleType type, JsonElement definition, RuleOrigin origin = RuleOrigin.User)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (definition.ValueKind != JsonValueKind.Object)
        {
            return Failed(DefinitionErrorCodes.Parse, "$", "A rule definition is a mapping.");
        }

        var errors = new List<RuleDiagnostic>();
        if (definition.TryGetProperty("key", out var k) && !(k.ValueKind == JsonValueKind.String && k.GetString() == key))
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "key", $"The definition's key must be the rule's key, '{key}'."));
        }

        if (definition.TryGetProperty("type", out var t) && !(t.ValueKind == JsonValueKind.String && t.GetString() == type.ToWire()))
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "type", $"The definition's type must be the rule's type, '{type.ToWire()}'."));
        }

        if (type != UserPackRuleType.Check)
        {
            RuleDefinition? other = type switch
            {
                UserPackRuleType.Compute => ReadCompute(key, definition, errors),
                UserPackRuleType.Render => ReadRender(key, definition, errors),
                _ => ReadFetch(key, definition, origin, errors),
            };
            return new RuleParseResult(errors.Count == 0 ? other : null, errors);
        }

        foreach (var unknown in definition.EnumerateObject().Where(p => p.Name is not ("key" or "type" or "inputs" or "checks")))
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, unknown.Name, $"Unknown key '{unknown.Name}' in a check rule."));
        }

        var inputs = definition.TryGetProperty("inputs", out var i) && i.ValueKind != JsonValueKind.Null
            ? RuleInputsJson.Parse(i, "inputs", errors)
            : null;
        var names = inputs is null ? [] : inputs.Entries.Select(e => e.Name).ToList();
        var checks = new List<CheckDefinition>();
        if (!definition.TryGetProperty("checks", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "checks", "A check rule needs a list of at least one check."));
        }
        else if (list.GetArrayLength() > MaxChecks)
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "checks", $"A rule holds at most {MaxChecks} checks, not {list.GetArrayLength()}."));
        }
        else
        {
            var index = 0;
            foreach (var item in list.EnumerateArray())
            {
                if (new CheckReader(item, index++, names, errors).Read() is { } check)
                {
                    checks.Add(check);
                }
            }

            foreach (var duplicate in checks.Where(c => c.Id is not null).GroupBy(c => c.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, duplicate.Last().Path + ".id", $"Check id '{duplicate.Key}' is used more than once."));
            }
        }

        return new RuleParseResult(errors.Count == 0 ? new CheckRule(key, checks) { Inputs = inputs } : null, errors);
    }

    private static RuleParseResult Failed(string code, string path, string message) => new(null, [new RuleDiagnostic(code, path, message)]);

    /// <summary>Reads one check, adding its problems to the rule's.</summary>
    private sealed class CheckReader(JsonElement check, int index, IReadOnlyList<string> inputs, List<RuleDiagnostic> errors)
    {
        private readonly string _path = string.Create(CultureInfo.InvariantCulture, $"checks[{index}]");

        public CheckDefinition? Read()
        {
            if (check.ValueKind != JsonValueKind.Object)
            {
                Error(DefinitionErrorCodes.Parse, _path, "A check is a mapping with a 'kind'.");
                return null;
            }

            var kindName = check.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            if (CheckKinds.Find(kindName) is not { } kind)
            {
                Error(DefinitionErrorCodes.Parse, _path + ".kind",
                    $"'kind' must be one of {string.Join(", ", CheckKinds.All.Select(c => c.Name))}{(kindName is null ? string.Empty : $", not '{kindName}'")}.");
                return null;
            }

            foreach (var unknown in check.EnumerateObject().Where(p => !CheckKinds.CommonKeys.Contains(p.Name) && kind.Parameters.All(q => q.Name != p.Name)))
            {
                Error(DefinitionErrorCodes.Parse, $"{_path}.{unknown.Name}", $"'{unknown.Name}' isn't a parameter of a '{kind.Name}' check.");
            }

            var itemName = ItemName(kind);
            var perItem = itemName is null ? inputs : [.. inputs, itemName];
            var formulas = new Dictionary<string, RuleFormula>(StringComparer.Ordinal);
            foreach (var parameter in kind.Parameters.Where(p => p.Type == CheckParameterType.Formula))
            {
                if (FormulaAt(parameter.Name, parameter.Required, parameter.PerItem ? perItem : inputs, itemName) is { } formula)
                {
                    formulas[parameter.Name] = formula;
                }
            }

            var message = Message(kind, itemName);
            var id = OptionalText("id");
            if (id is not null && !CheckId().IsMatch(id))
            {
                Error(DefinitionErrorCodes.Parse, _path + ".id", $"Check id '{id}' must be a letter then up to 19 letters, digits, '_' or '-'.");
            }

            var when = FormulaAt("when", required: false, inputs, itemName: null);
            var (unit, skipWindows, allowAbsolute, asWritten) = (Unit(kind), Flag("skip_windows"), Flag("allow_absolute"), Flag("as_written"));
            return message is null ? null : new CheckDefinition(kind.Kind, index, message)
            {
                Id = id,
                When = when,
                As = itemName,
                Formulas = formulas,
                Unit = unit,
                SkipWindows = skipWindows,
                AllowAbsolute = allowAbsolute,
                AsWritten = asWritten,
                ItemPath = RulePaths.DocumentPath(formulas.GetValueOrDefault(kind.Kind == CheckKind.BannedPhrases ? "texts" : "over")?.Expression, inputs),
            };
        }

        /// <summary>The item variable (<c>as</c>): required with <c>over</c>, and only with it.</summary>
        private string? ItemName(CheckKindInfo kind)
        {
            var name = OptionalText("as");
            var hasOver = check.TryGetProperty("over", out var over) && over.ValueKind != JsonValueKind.Null;
            if (kind.Parameters.All(p => p.Name != "as"))
            {
                return null;
            }

            if (!hasOver && check.TryGetProperty("where", out var where) && where.ValueKind != JsonValueKind.Null)
            {
                Error(DefinitionErrorCodes.Parse, _path + ".where", "'where' filters the items of 'over', which this check doesn't have.");
            }

            if (name is null)
            {
                if (hasOver)
                {
                    Error(DefinitionErrorCodes.Parse, _path + ".as", "'as' is required with 'over': the name of each item.");
                }

                return null;
            }

            if (!hasOver)
            {
                if (kind.Parameters.Any(p => p is { Name: "over", Required: false }))
                {
                    Error(DefinitionErrorCodes.Parse, _path + ".as", "'as' names the items of 'over', which this check doesn't have.");
                }
            }
            else if (!CheckKinds.IsItemName(name) || inputs.Contains(name, StringComparer.Ordinal))
            {
                Error(DefinitionErrorCodes.Parse, _path + ".as", $"'{name}' can't name the items: use a lower-case name that isn't an input.");
            }

            return name;
        }

        private RuleFormula? FormulaAt(string name, bool required, IReadOnlyList<string> names, string? itemName)
        {
            var path = $"{_path}.{name}";
            if (!check.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                if (required)
                {
                    Error(DefinitionErrorCodes.Parse, path, $"'{name}' is required.");
                }

                return null;
            }

            if (CheckKinds.FormulaText(value) is not { } source)
            {
                Error(DefinitionErrorCodes.Parse, path, $"'{name}' is a formula, written as text.");
                return null;
            }

            var parsed = Formula.Parse(source);
            if (parsed.Expression is null)
            {
                Add(parsed.Error!, path);
                return null;
            }

            var problems = Formula.Check(parsed.Expression, names);
            foreach (var problem in problems)
            {
                Add(problem, path);
            }

            return problems.Count > 0 ? null : new RuleFormula(path, parsed.Expression, itemName is not null && RulePaths.Reads(parsed.Expression.Root, itemName));
        }

        private MessageTemplate? Message(CheckKindInfo kind, string? itemName)
        {
            var path = _path + ".message";
            if (OptionalText("message") is not { } source || source.Trim().Length == 0)
            {
                Error(DefinitionErrorCodes.Parse, path, "'message' is required: the finding's text.");
                return null;
            }

            var (template, error) = MessageTemplate.Parse(source);
            if (template is null)
            {
                Add(error!, path);
                return null;
            }

            var names = inputs.Concat(CheckKinds.MessageNames(kind, itemName)).ToList();
            var ok = true;
            foreach (var formula in template.Formulas)
            {
                foreach (var problem in Formula.Check(formula.Expression, names))
                {
                    Add(problem with { Position = formula.Offset + (problem.Position ?? 0) }, path);
                    ok = false;
                }
            }

            return ok ? template : null;
        }

        private CheckUnit Unit(CheckKindInfo kind)
        {
            if (kind.Parameters.All(p => p.Type != CheckParameterType.Unit))
            {
                return CheckUnit.Characters;
            }

            var text = OptionalText("unit");
            if (EnumStrings.TryParse<CheckUnit>(text, out var unit))
            {
                return unit;
            }

            Error(DefinitionErrorCodes.Parse, _path + ".unit", $"'unit' is required: one of {string.Join(", ", CheckKinds.Units)}.");
            return CheckUnit.Characters;
        }

        private bool Flag(string name)
        {
            if (!check.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return false;
            }

            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.ValueKind == JsonValueKind.True;
            }

            Error(DefinitionErrorCodes.Parse, $"{_path}.{name}", $"'{name}' is true or false.");
            return false;
        }

        private string? OptionalText(string name)
        {
            if (!check.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            Error(DefinitionErrorCodes.Parse, $"{_path}.{name}", $"'{name}' is text.");
            return null;
        }

        private void Add(FormulaError error, string path) => errors.Add(new RuleDiagnostic(error.Code, path, error.Message, error.Position));

        private void Error(string code, string path, string message) => errors.Add(new RuleDiagnostic(code, path, message));
    }
}
