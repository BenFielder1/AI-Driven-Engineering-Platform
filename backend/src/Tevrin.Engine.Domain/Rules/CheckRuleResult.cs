using System.Diagnostics.CodeAnalysis;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-514: one formula evaluation of a rule, for the rule tester: the formula's path in the rule (<c>checks[0].that</c>,
/// <c>checks[1].message</c>), the item it was evaluated for (<c>lines[1]</c>; <c>null</c> for a check-level formula), its
/// source, and its value or error (with the error's position in the formula).
/// </summary>
public sealed record RuleTraceEntry(string Path, string? Item, string Formula, FormulaValue? Value, FormulaError? Error);

/// <summary>
/// FR-512, §4.117: what a check rule found. <see cref="Findings"/> are in check order, then document order, each
/// <c>&lt;id&gt;: &lt;message&gt;</c>. A run-time formula error (<c>FORMULA_EVAL</c>, <c>FORMULA_LIMIT</c>) stops the
/// evaluation: it is <see cref="Error"/>, and also the last finding, <c>&lt;rule key&gt;: &lt;error&gt;</c>, so the output is
/// rejected as a guard's unreadable output is. <see cref="Steps"/> are the formula steps the evaluation took (all of its
/// formulas share one budget); <see cref="Trace"/> is filled only when asked for (the rule tester).
/// </summary>
public sealed record CheckRuleResult(IReadOnlyList<string> Findings, FormulaError? Error, int Steps, IReadOnlyList<RuleTraceEntry> Trace)
{
    /// <summary>No finding: the output passes the rule.</summary>
    public bool Passed => Findings.Count == 0;

    /// <summary>The evaluation stopped on a bound (<c>FORMULA_LIMIT</c>, FR-521).</summary>
    public bool LimitHit => Error?.Code == FormulaErrorCodes.Limit;
}

/// <summary>How a rule is evaluated: with a trace (the rule tester) of at most <see cref="MaxTraceEntries"/> entries.</summary>
public sealed record RuleEvaluationOptions
{
    public static RuleEvaluationOptions Default { get; } = new();

    public bool Trace { get; init; }

    public int MaxTraceEntries { get; init; } = 500;
}

/// <summary>Input values with a few names laid over them (the item variable, a kind's message values), without copying the
/// inputs per item.</summary>
internal sealed class RuleScope(IReadOnlyDictionary<string, FormulaValue> inputs, IReadOnlyList<KeyValuePair<string, FormulaValue>> overlay)
    : IReadOnlyDictionary<string, FormulaValue>
{
    public FormulaValue this[string key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);

    public IEnumerable<string> Keys => this.Select(p => p.Key);

    public IEnumerable<FormulaValue> Values => this.Select(p => p.Value);

    public int Count => Keys.Count();

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out FormulaValue value)
    {
        for (var i = overlay.Count - 1; i >= 0; i--)
        {
            if (string.Equals(overlay[i].Key, key, StringComparison.Ordinal))
            {
                value = overlay[i].Value;
                return true;
            }
        }

        return inputs.TryGetValue(key, out value);
    }

    public IEnumerator<KeyValuePair<string, FormulaValue>> GetEnumerator() =>
        overlay.Reverse().Concat(inputs).DistinctBy(p => p.Key, StringComparer.Ordinal).GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
