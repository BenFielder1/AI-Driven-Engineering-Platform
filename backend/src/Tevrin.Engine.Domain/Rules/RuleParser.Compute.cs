using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-515 (1.0.0, §4.120): reading a computation: <c>{ inputs?, let?, output?: { format?, value }, fail_when?: { when,
/// message }, wait_when?, outcomes?: [{ metric, value, when? }] }</c>, with at least an <c>output</c> or an outcome.
/// <c>let</c> and <c>output.value</c> are read in declared order from a mapping (a rule file) or, as they are stored
/// (D-1.0.0-56), from a list of <c>{ name, formula }</c> (and, in <c>output.value</c>, <c>{ name, value: [ … ] }</c> for a
/// nested mapping); <see cref="RuleDefinitionForm"/> converts between the two.
/// </summary>
public static partial class RuleParser
{
    /// <summary>The most <c>let</c> names one computation declares.</summary>
    public const int MaxLets = 50;

    /// <summary>FR-620: the most data sources (<c>{ fetch: &lt;key&gt; }</c> inputs) one computation runs.</summary>
    public const int MaxFetchInputs = 3;

    /// <summary>The most outcomes one computation records.</summary>
    public const int MaxOutcomes = 20;

    /// <summary>The most leaves an output tree (<c>output.value</c>, <c>shape</c>) has.</summary>
    public const int MaxOutputLeaves = 200;

    /// <summary>How deep an output tree's mappings nest.</summary>
    public const int MaxOutputDepth = 8;

    private static readonly string[] ComputeKeys = ["key", "type", "inputs", "let", "output", "fail_when", "wait_when", "outcomes"];

    private static ComputeRule? ReadCompute(string key, JsonElement definition, List<RuleDiagnostic> errors)
    {
        var reader = new DefinitionReader(errors);
        reader.UnknownKeys(definition, ComputeKeys, "a computation");
        var inputs = definition.TryGetProperty("inputs", out var i) && i.ValueKind != JsonValueKind.Null ? RuleInputsJson.Parse(i, "inputs", errors, allowFetch: true) : null;
        if ((inputs?.Entries.Count(e => e.Kind == DeclaredInputKind.Fetch) ?? 0) > MaxFetchInputs)
        {
            reader.Error("inputs", $"A computation runs at most {MaxFetchInputs} data sources ('fetch' inputs).");
        }

        var scope = new ScopeNames(inputs);
        reader.Scope = scope;
        var lets = ReadLets(reader, definition, scope, "A computation");

        ComputeOutput? output = null;
        if (definition.TryGetProperty("output", out var o) && o.ValueKind != JsonValueKind.Null)
        {
            output = ReadOutput(reader, o, scope);
        }

        ComputeFailure? failure = null;
        if (definition.TryGetProperty("fail_when", out var f) && f.ValueKind != JsonValueKind.Null)
        {
            failure = ReadFailure(reader, f, scope);
        }

        var wait = definition.TryGetProperty("wait_when", out var w) && w.ValueKind != JsonValueKind.Null
            ? reader.Formula(w, "wait_when", scope.Names)
            : null;
        var outcomes = definition.TryGetProperty("outcomes", out var oc) && oc.ValueKind != JsonValueKind.Null
            ? ReadOutcomes(reader, oc, scope)
            : [];
        if (output is null && outcomes.Count == 0 && !reader.Failed)
        {
            reader.Error("output", "A computation needs an 'output' or at least one outcome.");
        }

        return reader.Failed ? null : new ComputeRule(key, lets)
        {
            Inputs = inputs,
            Output = output,
            FailWhen = failure,
            WaitWhen = wait,
            Outcomes = outcomes,
            PlaceNames = scope.PlaceNamesRead(),
        };
    }

    /// <summary>A rule's <c>let</c> names, in order, each added to <paramref name="scope"/> for the formulas after it.</summary>
    private static List<RuleLet> ReadLets(DefinitionReader reader, JsonElement definition, ScopeNames scope, string what)
    {
        var lets = new List<RuleLet>();
        if (!definition.TryGetProperty("let", out var letJson) || letJson.ValueKind == JsonValueKind.Null)
        {
            return lets;
        }

        var entries = reader.Entries(letJson, "let", "formula") ?? [];
        if (entries.Count > MaxLets)
        {
            reader.Error("let", $"{what} declares at most {MaxLets} 'let' names, not {entries.Count}.");
        }

        foreach (var (name, value, path) in entries.Take(MaxLets))
        {
            if (!reader.NewName(name, path, scope))
            {
                continue;
            }

            if (reader.Formula(value, path, scope.Names) is { } formula)
            {
                lets.Add(new RuleLet(name, formula));
            }

            scope.Add(name);
        }

        return lets;
    }

    private static ComputeOutput? ReadOutput(DefinitionReader reader, JsonElement output, ScopeNames scope)
    {
        if (output.ValueKind != JsonValueKind.Object)
        {
            reader.Error("output", "'output' is a mapping: { format, value }.");
            return null;
        }

        reader.UnknownKeys(output, ["format", "value"], "'output'", "output.");
        var format = reader.Format(output, "output.format");
        if (!output.TryGetProperty("value", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            reader.Error("output.value", "'value' is required: the artefact, a mapping whose leaves are formulas.");
            return null;
        }

        var tree = reader.Tree(value, "output.value", scope.Names);
        return tree is null ? null : new ComputeOutput(format, tree);
    }

    private static ComputeFailure? ReadFailure(DefinitionReader reader, JsonElement failure, ScopeNames scope)
    {
        if (failure.ValueKind != JsonValueKind.Object)
        {
            reader.Error("fail_when", "'fail_when' is a mapping: { when, message }.");
            return null;
        }

        reader.UnknownKeys(failure, ["when", "message"], "'fail_when'", "fail_when.");
        var when = failure.TryGetProperty("when", out var w) && w.ValueKind != JsonValueKind.Null
            ? reader.Formula(w, "fail_when.when", scope.Names)
            : reader.Missing("fail_when.when", "'when' is required: the condition that fails the stage.");
        var message = failure.TryGetProperty("message", out var m) ? reader.Message(m, "fail_when.message", scope.Names) : null;
        if (message is null && !failure.TryGetProperty("message", out _))
        {
            reader.Error("fail_when.message", "'message' is required: the stage error's text.");
        }

        return when is null || message is null ? null : new ComputeFailure(when, message);
    }

    private static List<ComputeOutcome> ReadOutcomes(DefinitionReader reader, JsonElement outcomes, ScopeNames scope)
    {
        var list = new List<ComputeOutcome>();
        if (outcomes.ValueKind != JsonValueKind.Array || outcomes.GetArrayLength() > MaxOutcomes)
        {
            reader.Error("outcomes", $"'outcomes' is a list of at most {MaxOutcomes} {{ metric, value, when }}.");
            return list;
        }

        var index = 0;
        foreach (var item in outcomes.EnumerateArray())
        {
            var path = string.Create(CultureInfo.InvariantCulture, $"outcomes[{index++}]");
            if (item.ValueKind != JsonValueKind.Object)
            {
                reader.Error(path, "An outcome is { metric, value, when }.");
                continue;
            }

            reader.UnknownKeys(item, ["metric", "value", "when"], "an outcome", path + ".");
            var metric = item.TryGetProperty("metric", out var m) && m.ValueKind == JsonValueKind.String && DeclaredInputRules.NamePattern().IsMatch(m.GetString()!)
                ? m.GetString()
                : null;
            if (metric is null)
            {
                reader.Error(path + ".metric", "'metric' is required: a declared outcome metric (lower-case letters, digits and '_').");
            }
            else if (list.Any(o => o.Metric == metric))
            {
                reader.Error(path + ".metric", $"Metric '{metric}' is recorded more than once.");
            }

            var value = item.TryGetProperty("value", out var v) && v.ValueKind != JsonValueKind.Null
                ? reader.Formula(v, path + ".value", scope.Names)
                : reader.Missing(path + ".value", "'value' is required: the formula of the observed value.");
            var when = item.TryGetProperty("when", out var w) && w.ValueKind != JsonValueKind.Null ? reader.Formula(w, path + ".when", scope.Names) : null;
            if (metric is not null && value is not null)
            {
                list.Add(new ComputeOutcome(metric, value, when));
            }
        }

        return list;
    }

    /// <summary>The names a computation's or data source's formulas may use as they are read: its inputs, the place names
    /// (<see cref="RuleScopeNames"/>) not hidden by an input, and the names declared so far.</summary>
    private sealed class ScopeNames
    {
        private readonly List<string> _names = [];
        private readonly HashSet<string> _inputs = new(StringComparer.Ordinal);
        private readonly List<FormulaExpression> _read = [];

        public ScopeNames(DeclaredInputs? inputs)
        {
            foreach (var entry in inputs?.Entries ?? [])
            {
                _names.Add(entry.Name);
                _inputs.Add(entry.Name);
            }

            _names.AddRange(RuleScopeNames.All.Where(n => !_inputs.Contains(n)));
        }

        public IReadOnlyList<string> Names => _names;

        public bool IsInput(string name) => _inputs.Contains(name);

        public bool IsDeclared(string name) => _names.Contains(name, StringComparer.Ordinal) && !RuleScopeNames.All.Contains(name, StringComparer.Ordinal);

        public void Add(string name)
        {
            if (RuleScopeNames.All.Contains(name, StringComparer.Ordinal))
            {
                // A declared name hides the place name for every formula after it.
                _inputs.Add(name);
                return;
            }

            _names.Add(name);
        }

        public void Saw(FormulaExpression expression) => _read.Add(expression);

        /// <summary>The place names some formula reads (conservatively) that no input or declared name hides.</summary>
        public IReadOnlyList<string> PlaceNamesRead() =>
            [.. RuleScopeNames.All.Where(n => !_inputs.Contains(n) && _read.Any(e => RulePaths.Reads(e.Root, n)))];
    }

    /// <summary>Shared readers of compute and fetch definitions, each adding its problems to the rule's.</summary>
    private sealed class DefinitionReader(List<RuleDiagnostic> errors)
    {
        private int _leaves;

        public ScopeNames? Scope { get; set; }

        public bool Failed => errors.Count > 0;

        public void Error(string path, string message) => errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path, message));

        public RuleFormula? Missing(string path, string message)
        {
            Error(path, message);
            return null;
        }

        public void UnknownKeys(JsonElement obj, IReadOnlyCollection<string> allowed, string what, string prefix = "")
        {
            foreach (var unknown in obj.EnumerateObject().Where(p => !allowed.Contains(p.Name)))
            {
                Error(prefix + unknown.Name, $"Unknown key '{unknown.Name}' in {what}.");
            }
        }

        /// <summary>A formula at <paramref name="path"/>, parsed and checked against <paramref name="names"/>.</summary>
        public RuleFormula? Formula(JsonElement value, string path, IReadOnlyList<string> names)
        {
            if (CheckKinds.FormulaText(value) is not { } source)
            {
                Error(path, "A formula is written as text.");
                return null;
            }

            var parsed = Domain.Formulas.Formula.Parse(source);
            if (parsed.Expression is null)
            {
                Add(parsed.Error!, path);
                return null;
            }

            var problems = Domain.Formulas.Formula.Check(parsed.Expression, [.. names]);
            foreach (var problem in problems)
            {
                Add(problem, path);
            }

            Scope?.Saw(parsed.Expression);
            return problems.Count > 0 ? null : new RuleFormula(path, parsed.Expression);
        }

        public MessageTemplate? Message(JsonElement value, string path, IReadOnlyList<string> names)
        {
            if (value.ValueKind != JsonValueKind.String || value.GetString()!.Trim().Length == 0)
            {
                Error(path, "A message is text.");
                return null;
            }

            var (template, error) = MessageTemplate.Parse(value.GetString()!);
            if (template is null)
            {
                Add(error!, path);
                return null;
            }

            var ok = true;
            foreach (var formula in template.Formulas)
            {
                foreach (var problem in Domain.Formulas.Formula.Check(formula.Expression, [.. names]))
                {
                    Add(problem with { Position = formula.Offset + (problem.Position ?? 0) }, path);
                    ok = false;
                }

                Scope?.Saw(formula.Expression);
            }

            return ok ? template : null;
        }

        public RuleOutputFormat Format(JsonElement owner, string path)
        {
            if (!owner.TryGetProperty("format", out var f) || f.ValueKind == JsonValueKind.Null)
            {
                return RuleOutputFormat.Indented;
            }

            if (f.ValueKind == JsonValueKind.String && Common.EnumStrings.TryParse<RuleOutputFormat>(f.GetString(), out var format))
            {
                return format;
            }

            Error(path, "'format' is indented or compact.");
            return RuleOutputFormat.Indented;
        }

        /// <summary>
        /// Named entries in declared order: from a mapping (<c>name: value</c>) or a list of <c>{ name, &lt;valueKey&gt; }</c>
        /// (the stored form). <c>null</c> when <paramref name="value"/> is neither.
        /// </summary>
        public List<(string Name, JsonElement Value, string Path)>? Entries(JsonElement value, string path, string valueKey, string? otherKey = null)
        {
            var entries = new List<(string, JsonElement, string)>();
            if (value.ValueKind == JsonValueKind.Object)
            {
                entries.AddRange(value.EnumerateObject().Select(p => (p.Name, p.Value, $"{path}.{p.Name}")));
                return entries;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                Error(path, $"'{Last(path)}' is a mapping of names to formulas.");
                return null;
            }

            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                var at = string.Create(CultureInfo.InvariantCulture, $"{path}[{index++}]");
                var name = item.ValueKind == JsonValueKind.Object && item.TryGetProperty(RuleDefinitionForm.NameKey, out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                var hasValue = item.ValueKind == JsonValueKind.Object && item.TryGetProperty(valueKey, out _);
                var hasOther = otherKey is not null && item.ValueKind == JsonValueKind.Object && item.TryGetProperty(otherKey, out _);
                if (name is null || hasValue == hasOther || item.EnumerateObject().Count() != 2)
                {
                    Error(at, $"An entry is {{ name, {valueKey} }}{(otherKey is null ? string.Empty : $" or {{ name, {otherKey} }}")}.");
                    continue;
                }

                entries.Add((name, item.GetProperty(hasValue ? valueKey : otherKey!), $"{path}.{name}"));
            }

            return entries;
        }

        /// <summary>An output tree: a formula leaf, or a mapping (or stored list) of keys to sub-trees, in declared order.</summary>
        public RuleOutputNode? Tree(JsonElement value, string path, IReadOnlyList<string> names, int depth = 0)
        {
            if (value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                if (++_leaves > MaxOutputLeaves)
                {
                    Error(path, $"An output has at most {MaxOutputLeaves} formulas.");
                    return null;
                }

                return Formula(value, path, names) is { } formula ? new RuleOutputFormula(formula) : null;
            }

            if (depth >= MaxOutputDepth)
            {
                Error(path, $"An output nests at most {MaxOutputDepth} mappings deep.");
                return null;
            }

            var entries = Entries(value, path, "formula", "value");
            if (entries is null)
            {
                return null;
            }

            var nodes = new List<RuleOutputEntry>();
            foreach (var (name, child, at) in entries)
            {
                if (name.Length is 0 or > 100 || nodes.Any(e => e.Name == name))
                {
                    Error(at, $"Output key '{name}' must be 1–100 characters and appear once.");
                    continue;
                }

                if (Tree(child, at, names, depth + 1) is { } node)
                {
                    nodes.Add(new RuleOutputEntry(name, node));
                }
            }

            return new RuleOutputMap(nodes);
        }

        /// <summary>A new name (a <c>let</c>, a request): a formula identifier, not an input, not declared before.</summary>
        public bool NewName(string name, string path, ScopeNames scope)
        {
            if (!CheckKinds.IsItemName(name))
            {
                Error(path, $"'{name}' must be lower-case letters, digits or '_', starting with a letter (at most 40 characters).");
                return false;
            }

            if (scope.IsInput(name) || scope.IsDeclared(name))
            {
                Error(path, $"'{name}' is already an input or declared above.");
                return false;
            }

            return true;
        }

        private void Add(FormulaError error, string path) => errors.Add(new RuleDiagnostic(error.Code, path, error.Message, error.Position));

        private static string Last(string path) => path[(path.LastIndexOf('.') + 1)..];
    }
}
