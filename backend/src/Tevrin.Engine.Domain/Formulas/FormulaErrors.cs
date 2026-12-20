using System.Globalization;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-510, FR-521, §4.117, §6: the formula error codes. <see cref="Syntax"/> and <see cref="UnknownName"/> are definition
/// diagnostics, found when a rule is saved (with a position). <see cref="Eval"/> and <see cref="Limit"/> happen at run time:
/// in a check they become the finding <c>&lt;rule key&gt;: &lt;error&gt;</c>; in a computation or data source they fail the
/// stage (so they are also <see cref="EngineErrorCodes"/> stage errors).
/// </summary>
public static class FormulaErrorCodes
{
    public const string Syntax = "FORMULA_SYNTAX";
    public const string UnknownName = "FORMULA_UNKNOWN_NAME";
    public const string Eval = EngineErrorCodes.FormulaEval;
    public const string Limit = EngineErrorCodes.FormulaLimit;
}

/// <summary>
/// A formula error: a <see cref="FormulaErrorCodes"/> code, a message, and the zero-based character offset in the source it
/// is about (<c>null</c> when it isn't about one place, such as a result that is too large).
/// </summary>
public sealed record FormulaError(string Code, string Message, int? Position = null)
{
    /// <summary>The error as one line: <c>FORMULA_EVAL: division by zero (at 2)</c>.</summary>
    public override string ToString() =>
        Position is { } p
            ? string.Create(CultureInfo.InvariantCulture, $"{Code}: {Message} (at {p})")
            : $"{Code}: {Message}";
}

/// <summary>§4.117 and FR-521: the bounds every formula is held to. Exceeding one is <c>FORMULA_LIMIT</c>.</summary>
public static class FormulaLimits
{
    /// <summary>The longest formula source, in characters.</summary>
    public const int MaxSourceLength = 2_000;

    /// <summary>The deepest nesting of brackets, calls, macro bodies, unary operators and conditionals.</summary>
    public const int MaxNestingDepth = 32;

    /// <summary>The tallest syntax tree (a guard for long operator chains such as <c>a + b + … </c>, so evaluation can't
    /// exhaust the stack).</summary>
    public const int MaxTreeHeight = 256;

    /// <summary>Steps per evaluation: one per node visited and one per macro iteration.</summary>
    public const int MaxSteps = 100_000;

    /// <summary>FR-619 (1.1.0, §4.130): a check rule's step budget, shared by all of its checks (the
    /// <see cref="MaxWork"/> limit still applies).</summary>
    public const int MaxCheckRuleSteps = 1_000_000;

    /// <summary>FR-618 (1.1.0, §4.129): a template rule's step budget, shared by every formula of one render (the
    /// <see cref="MaxWork"/> limit still applies).</summary>
    public const int MaxRenderSteps = 1_000_000;

    /// <summary>The longest string a formula may build, in characters.</summary>
    public const int MaxStringLength = 100_000;

    /// <summary>The largest result, as UTF-8 JSON bytes (256 KB).</summary>
    public const int MaxResultBytes = 256 * 1024;

    /// <summary>FR-521: the largest value a formula may build (its estimated JSON size, counting every place a shared value
    /// appears), checked as each list, map or string is built, so a value can't grow past it unseen (1 MB; inputs aren't
    /// held to it, the result is held to <see cref="MaxResultBytes"/>).</summary>
    public const long MaxValueBytes = 1024 * 1024;

    /// <summary>The largest <c>range(n)</c>.</summary>
    public const int MaxRange = 10_000;

    /// <summary>
    /// The work an evaluation may do besides its steps: one unit per character a function reads or builds and one per list
    /// item it builds. It bounds memory and time where one step does a lot (a 100,000-character string copied in a
    /// 10,000-item <c>map</c>).
    /// </summary>
    public const long MaxWork = 10_000_000;

    /// <summary>FR-521: the longest <c>matches</c> pattern, in characters.</summary>
    public const int MaxPatternLength = 500;

    /// <summary>FR-521: how long one <c>matches</c> call may run.</summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>The deepest JSON <c>parse_json</c> reads.</summary>
    public const int MaxJsonDepth = 64;
}

/// <summary>A formula error raised inside the parser, checker or evaluator; the public entry points turn it into a
/// <see cref="FormulaError"/> result, so it never escapes.</summary>
internal sealed class FormulaException(FormulaError error) : Exception(error.Message)
{
    public FormulaError Error { get; } = error;

    public static FormulaException Eval(string message, int? position) => new(new FormulaError(FormulaErrorCodes.Eval, message, position));

    public static FormulaException Limit(string message, int? position) => new(new FormulaError(FormulaErrorCodes.Limit, message, position));

    public static FormulaException Syntax(string message, int position) => new(new FormulaError(FormulaErrorCodes.Syntax, message, position));
}
