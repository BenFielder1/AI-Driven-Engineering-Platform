using System.Text.RegularExpressions;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-521, §4.117: one evaluation's budget: its steps (one per node visited and per macro iteration; at most
/// <c>maxSteps</c>: <see cref="FormulaLimits.MaxSteps"/>, or a rule's own budget, 1.1.0 §4.130), its work (characters read
/// or built and list items built by functions, at most <see cref="FormulaLimits.MaxWork"/> whatever the step budget), its
/// cancellation, and its compiled <c>matches</c> patterns.
/// </summary>
internal sealed class EvaluationBudget(CancellationToken cancellationToken, int maxSteps = FormulaLimits.MaxSteps)
{
    private const int CancellationCheckInterval = 256;

    private readonly Dictionary<string, Regex> _patterns = new(StringComparer.Ordinal);

    public int Steps { get; private set; }

    public long Work { get; private set; }

    public void Step(int position)
    {
        if (++Steps > maxSteps)
        {
            throw FormulaException.Limit($"the formula took more than {maxSteps} steps", position);
        }

        if (Steps % CancellationCheckInterval == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    public void Charge(long units, int position)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Work = FormulaValue.Add(Work, units);
        if (Work > FormulaLimits.MaxWork)
        {
            throw FormulaException.Limit($"the formula did more than {FormulaLimits.MaxWork} units of text and list work", position);
        }
    }

    /// <summary>Charges a value a function or operator built (its characters, or every value a list or map holds, shared or
    /// not), and checks the string length and built value size bounds.</summary>
    public FormulaValue Built(FormulaValue value, int position)
    {
        if (value.EstimatedBytes > FormulaLimits.MaxValueBytes)
        {
            throw FormulaException.Limit($"a value is larger than {FormulaLimits.MaxValueBytes / 1024} KB as JSON", position);
        }

        switch (value)
        {
            case FormulaString text:
                if (text.Value.Length > FormulaLimits.MaxStringLength)
                {
                    throw FormulaException.Limit($"a string is longer than {FormulaLimits.MaxStringLength} characters", position);
                }

                Charge(text.Value.Length, position);
                break;
            case FormulaList or FormulaMap:
                Charge(value.Nodes, position);
                break;
        }

        return value;
    }

    /// <summary>Charges walking <paramref name="value"/> (hashing or comparing every value in it) and returns
    /// <paramref name="items"/>.</summary>
    public IReadOnlyList<FormulaValue> ChargedList(FormulaValue value, int position, IReadOnlyList<FormulaValue> items)
    {
        Charge(value.Nodes, position);
        return items;
    }

    /// <summary>FR-521: a <c>matches</c> pattern, compiled once per evaluation with the non-backtracking engine and the
    /// 100 ms timeout.</summary>
    public Regex Pattern(string pattern, int position)
    {
        if (pattern.Length > FormulaLimits.MaxPatternLength)
        {
            throw FormulaException.Limit($"matches: the pattern is longer than {FormulaLimits.MaxPatternLength} characters", position);
        }

        if (_patterns.TryGetValue(pattern, out var regex))
        {
            return regex;
        }

        try
        {
            regex = new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, FormulaLimits.MatchTimeout);
        }
        catch (ArgumentException e)
        {
            throw FormulaException.Eval("matches: the pattern isn't valid: " + e.Message, position);
        }
        catch (NotSupportedException e)
        {
            throw FormulaException.Eval("matches: the pattern uses a feature that isn't supported: " + e.Message, position);
        }

        _patterns[pattern] = regex;
        return regex;
    }
}

/// <summary>A call of a catalogue function: its evaluated arguments, and typed readers that fail with <c>FORMULA_EVAL</c>
/// naming the function and argument.</summary>
internal sealed class FunctionCall(string name, IReadOnlyList<FormulaValue> arguments, int position, EvaluationBudget budget)
{
    public string Name => name;

    public int Position => position;

    public EvaluationBudget Budget => budget;

    public int Count => arguments.Count;

    public FormulaValue this[int index] => arguments[index];

    public bool Has(int index) => index < arguments.Count;

    public decimal Number(int index) => arguments[index] is FormulaNumber n ? n.Value : throw Wrong(index, "a number");

    /// <summary>An integer argument in [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public int Integer(int index, int min, int max)
    {
        var value = Number(index);
        if (value != decimal.Truncate(value) || value < min || value > max)
        {
            throw Fail($"argument {index + 1} must be a whole number from {min} to {max}");
        }

        return (int)value;
    }

    /// <summary>A string argument; <c>null</c> reads as the empty string, as the packs' tolerant readers do.</summary>
    public string Text(int index)
    {
        var text = arguments[index] switch
        {
            FormulaString t => t.Value,
            FormulaNull => string.Empty,
            _ => throw Wrong(index, "a string"),
        };
        budget.Charge(text.Length, position);
        return text;
    }

    public IReadOnlyList<FormulaValue> List(int index) => arguments[index] is FormulaList l ? l.Items : throw Wrong(index, "a list");

    /// <summary>A list argument; <c>null</c> reads as the empty list.</summary>
    public IReadOnlyList<FormulaValue> ListOrEmpty(int index) => arguments[index] is FormulaNull ? [] : List(index);

    /// <summary>A list argument whose items are all numbers.</summary>
    public List<decimal> Numbers(int index) =>
        [.. List(index).Select(v => v is FormulaNumber n ? n.Value : throw Fail($"argument {index + 1} must be a list of numbers, but holds a {v.KindName}"))];

    public FormulaException Fail(string message) => FormulaException.Eval($"{name}: {message}", position);

    private FormulaException Wrong(int index, string expected) =>
        Fail($"argument {index + 1} must be {expected}, not {arguments[index].KindName}");
}
