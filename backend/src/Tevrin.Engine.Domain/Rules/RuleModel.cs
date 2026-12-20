using System.Globalization;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-513 (1.0.0, §4.119, §4.120): a parsed rule: its key, its type (<see cref="UserPackRuleType"/>: <c>check</c>, and from
/// M95 <c>compute</c> and <c>fetch</c>) and the inputs it declares (<c>inputs:</c>, the §4.120 sources, resolved by the
/// engine where the rule is named). Parse one with <see cref="RuleParser"/>.
/// </summary>
public abstract record RuleDefinition(string Key, UserPackRuleType Type)
{
    /// <summary>The rule's declared inputs, or <c>null</c> when it declares none (it then reads nothing).</summary>
    public DeclaredInputs? Inputs { get; init; }

    /// <summary>The names its formulas may use: its inputs, in declared order.</summary>
    public IReadOnlyList<string> InputNames => Inputs is null ? [] : [.. Inputs.Entries.Select(e => e.Name)];
}

/// <summary>FR-512: a check rule: an ordered list of checks. Its findings come in check order, then document order.</summary>
public sealed record CheckRule(string Key, IReadOnlyList<CheckDefinition> Checks) : RuleDefinition(Key, UserPackRuleType.Check);

/// <summary>FR-512, §4.119: the kinds of check.</summary>
public enum CheckKind
{
    Require = 0,
    Each = 1,
    References = 2,
    Unique = 3,
    QuoteInSource = 4,
    NumbersGrounded = 5,
    BannedPhrases = 6,
    Length = 7,
}

/// <summary>§4.119: what a <c>length</c> check counts.</summary>
public enum CheckUnit
{
    Characters = 0,
    Words = 1,
    Items = 2,
}

/// <summary>
/// A formula of a rule, with the path it was written at (<c>checks[0].that</c>) and whether it reads the check's item
/// variable (<c>as</c>). A formula that doesn't is evaluated once per check, not once per item.
/// </summary>
public sealed record RuleFormula(string Path, FormulaExpression Expression, bool UsesItem = false)
{
    public string Source => Expression.Source;
}

/// <summary>
/// FR-512, §4.119: one check: its kind, optional <see cref="Id"/> (<c>T5</c>), optional <see cref="When"/> (the check is
/// skipped unless it is <c>true</c>), its <see cref="Message"/> template and its parameters. Formula parameters are in
/// <see cref="Formulas"/> by name (<c>over</c>, <c>that</c>, <c>ids</c>, …); <see cref="As"/> names the item inside a
/// per-item check; <see cref="ItemPath"/> is the document path of <c>over</c>'s list (<c>lines</c> for
/// <c>script.lines</c>), or <c>null</c> when <c>over</c> isn't a plain path (an item's <c>{path}</c> is then <c>[i]</c>).
/// </summary>
public sealed record CheckDefinition(CheckKind Kind, int Index, MessageTemplate Message)
{
    public string? Id { get; init; }

    public RuleFormula? When { get; init; }

    public string? As { get; init; }

    public IReadOnlyDictionary<string, RuleFormula> Formulas { get; init; } = new Dictionary<string, RuleFormula>(StringComparer.Ordinal);

    public CheckUnit Unit { get; init; } = CheckUnit.Characters;

    /// <summary><c>numbers_grounded</c>: leave lengths of time (<c>30-day</c>) out of the text's numbers (0.9.0 §4.90).</summary>
    public bool SkipWindows { get; init; }

    /// <summary><c>numbers_grounded</c>: a number also matches a source number's absolute value (<c>fell 2.8%</c> matches
    /// −2.8, 0.9.0 D-0.9.0-30).</summary>
    public bool AllowAbsolute { get; init; }

    /// <summary>FR-619 (1.1.0, §4.130): <c>numbers_grounded</c>'s <c>{value}</c> is the number as written, with its currency
    /// symbol and suffix (<c>45%</c>, <c>£1.2m</c>), not its digits alone (<c>45</c>).</summary>
    public bool AsWritten { get; init; }

    public string? ItemPath { get; init; }

    /// <summary>The path of the check in its rule (<c>checks[2]</c>).</summary>
    public string Path => string.Create(CultureInfo.InvariantCulture, $"checks[{Index}]");

    /// <summary>The formula parameter <paramref name="name"/>, or <c>null</c>.</summary>
    public RuleFormula? Formula(string name) => Formulas.GetValueOrDefault(name);

    /// <summary>The finding for <paramref name="message"/>: <c>&lt;id&gt;: &lt;message&gt;</c>, or the message alone when the
    /// check has no id.</summary>
    public string Finding(string message) => Id is null ? message : $"{Id}: {message}";
}

/// <summary>
/// A rule definition problem: a code (<c>FORMULA_SYNTAX</c>, <c>FORMULA_UNKNOWN_NAME</c>, <c>FORMULA_LIMIT</c>,
/// <c>DEF_PARSE</c>, <c>DEF_RULE_INPUT</c>, <c>RULE_EXAMPLE_FAILED</c>), the path in the rule (<c>checks[0].that</c>), a
/// message, and for a formula the zero-based character offset in that formula.
/// </summary>
public sealed record RuleDiagnostic(string Code, string Path, string Message, int? Position = null)
{
    public override string ToString() =>
        Position is { } p
            ? string.Create(CultureInfo.InvariantCulture, $"{Code} at {Path} (at {p}): {Message}")
            : $"{Code} at {Path}: {Message}";
}

/// <summary>FR-514: the rule diagnostic codes that aren't formula or definition codes.</summary>
public static class RuleErrorCodes
{
    /// <summary>An example's findings (or output) aren't what it expects.</summary>
    public const string ExampleFailed = "RULE_EXAMPLE_FAILED";
}
