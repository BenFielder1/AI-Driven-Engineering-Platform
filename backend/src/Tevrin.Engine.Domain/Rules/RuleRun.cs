using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>A run-time formula error that stops a computation or data source (§4.117: it fails the stage).</summary>
internal sealed class RuleStopException(FormulaError error) : Exception(error.Message)
{
    public FormulaError Error { get; } = error;
}

/// <summary>
/// FR-515, FR-516, FR-521: one evaluation of a computation or data source: its scope (the inputs, the place names, then each
/// <c>let</c> or response as it is added), one formula budget shared by all of its formulas (§4.120), and the tester's trace.
/// A formula error throws <see cref="RuleStopException"/> with the formula's path in its message.
/// </summary>
internal sealed class RuleRun
{
    /// <summary>The largest output artefact a computation or data source writes (1 MB, as any value a formula builds).</summary>
    public const int MaxOutputBytes = 1024 * 1024;

    private static readonly JsonWriterOptions Indented = new()
    {
        Indented = true,
        IndentSize = 2,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonWriterOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Dictionary<string, FormulaValue> _scope = new(StringComparer.Ordinal);
    private readonly List<RuleTraceEntry> _trace = [];
    private readonly EvaluationBudget _budget;
    private readonly RuleEvaluationOptions _options;

    private RuleRun(RuleEvaluationOptions? options, int maxSteps, CancellationToken cancellationToken)
    {
        _budget = new EvaluationBudget(cancellationToken, maxSteps);
        _options = options ?? RuleEvaluationOptions.Default;
    }

    public int Steps => _budget.Steps;

    public IReadOnlyList<RuleTraceEntry> Trace => _trace;

    /// <summary>
    /// A run of <paramref name="rule"/> over <paramref name="inputs"/> (a JSON object by input name; a declared input missing
    /// from it is <c>null</c>) and <paramref name="place"/> (the place names, hidden by an input of the same name). An input
    /// that can't be read is the returned <c>FORMULA_EVAL</c> error.
    /// </summary>
    public static (RuleRun Run, FormulaError? Error) Start(
        RuleDefinition rule,
        JsonElement inputs,
        IReadOnlyDictionary<string, FormulaValue>? place,
        CancellationToken cancellationToken,
        RuleEvaluationOptions? options = null,
        int maxSteps = FormulaLimits.MaxSteps)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var run = new RuleRun(options, maxSteps, cancellationToken);
        foreach (var (name, value) in place ?? new Dictionary<string, FormulaValue>())
        {
            run._scope[name] = value;
        }

        foreach (var name in rule.InputNames)
        {
            try
            {
                run._scope[name] = inputs.ValueKind == JsonValueKind.Object && inputs.TryGetProperty(name, out var value)
                    ? FormulaValue.FromJson(value)
                    : FormulaValue.Null;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return (run, new FormulaError(FormulaErrorCodes.Eval, $"inputs.{name}: {e.Message}"));
            }
        }

        foreach (var name in RuleScopeNames.All.Where(n => !run._scope.ContainsKey(n)))
        {
            run._scope[name] = FormulaValue.Null;
        }

        return (run, null);
    }

    /// <summary>One step of the shared budget (an <c>each</c> item, FR-618); <c>FORMULA_LIMIT</c> past it.</summary>
    public void Step()
    {
        try
        {
            _budget.Step(0);
        }
        catch (FormulaException e)
        {
            throw new RuleStopException(e.Error);
        }
    }

    /// <summary>Charges <paramref name="units"/> of text work to the shared budget (text a template writes, FR-618).</summary>
    public void Charge(long units)
    {
        try
        {
            _budget.Charge(units, 0);
        }
        catch (FormulaException e)
        {
            throw new RuleStopException(e.Error);
        }
    }

    /// <summary>Adds (or replaces) <paramref name="name"/> in the scope.</summary>
    public void Set(string name, FormulaValue value) => _scope[name] = value;

    public FormulaValue Evaluate(RuleFormula formula) => Evaluate(formula, FormulaLimits.MaxResultBytes);

    /// <summary>FR-618: <paramref name="formula"/> with its result held to <paramref name="maxResultBytes"/> (a value only
    /// read, such as a template's <c>each</c> list).</summary>
    public FormulaValue Evaluate(RuleFormula formula, int maxResultBytes)
    {
        var result = Formula.Evaluate(formula.Expression, _scope, _budget, maxResultBytes);
        if (_options.Trace && _trace.Count < _options.MaxTraceEntries)
        {
            _trace.Add(new RuleTraceEntry(formula.Path, null, formula.Source, result.Value, result.Error));
        }

        return result.Error is { } error
            ? throw new RuleStopException(error with { Message = $"{formula.Path}: {error.Message}" })
            : result.Value!;
    }

    /// <summary>A condition: <c>true</c> holds; <c>false</c> or <c>null</c> doesn't; anything else stops.</summary>
    public bool Holds(RuleFormula formula) => Evaluate(formula) switch
    {
        FormulaBoolean b => b.Value,
        FormulaNull => false,
        var other => throw Wrong(formula, $"must be true or false, not {other.KindName}"),
    };

    /// <summary>A message with its formulas inserted.</summary>
    public string Message(MessageTemplate template, string path)
    {
        var text = new StringBuilder();
        foreach (var part in template.Parts)
        {
            if (part.Formula is { } formula)
            {
                text.Append(MessageTemplate.Write(Evaluate(new RuleFormula(path, formula.Expression))));
            }
            else
            {
                text.Append(part.Text);
            }
        }

        return text.ToString();
    }

    /// <summary>The output tree <paramref name="node"/> as JSON text in <paramref name="format"/>, keys in declared order; at
    /// most <see cref="MaxOutputBytes"/> (<c>FORMULA_LIMIT</c>).</summary>
    public string Write(RuleOutputNode node, RuleOutputFormat format)
    {
        var buffer = new CappedBufferWriter(MaxOutputBytes);
        try
        {
            using (var writer = new Utf8JsonWriter(buffer, format == RuleOutputFormat.Compact ? Compact : Indented))
            {
                Write(writer, node);
            }

            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        catch (CappedBufferWriter.FullException)
        {
            throw new RuleStopException(new FormulaError(FormulaErrorCodes.Limit, $"the output is larger than {MaxOutputBytes / 1024} KB as JSON"));
        }
    }

    /// <summary>A value written as an output artefact (a data source without a shape).</summary>
    public static string Write(FormulaValue value, RuleOutputFormat format)
    {
        var buffer = new CappedBufferWriter(MaxOutputBytes);
        try
        {
            using (var writer = new Utf8JsonWriter(buffer, format == RuleOutputFormat.Compact ? Compact : Indented))
            {
                value.Write(writer);
            }

            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        catch (CappedBufferWriter.FullException)
        {
            throw new RuleStopException(new FormulaError(FormulaErrorCodes.Limit, $"the output is larger than {MaxOutputBytes / 1024} KB as JSON"));
        }
    }

    private void Write(Utf8JsonWriter writer, RuleOutputNode node)
    {
        switch (node)
        {
            case RuleOutputFormula leaf:
                Evaluate(leaf.Formula).Write(writer);
                break;
            case RuleOutputMap map:
                writer.WriteStartObject();
                foreach (var entry in map.Entries)
                {
                    writer.WritePropertyName(entry.Name);
                    Write(writer, entry.Node);
                }

                writer.WriteEndObject();
                break;
        }
    }

    public static RuleStopException Wrong(RuleFormula formula, string message) =>
        new(new FormulaError(FormulaErrorCodes.Eval, $"{formula.Path}: {message}"));
}
