using System.Text.RegularExpressions;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>The outcome of <see cref="Formula.Parse"/>: the expression, or the first syntax or limit error.</summary>
public sealed record FormulaParseResult(FormulaExpression? Expression, FormulaError? Error)
{
    public bool IsValid => Expression is not null;
}

/// <summary>The outcome of <see cref="Formula.Evaluate(FormulaExpression, IReadOnlyDictionary{string, FormulaValue}, CancellationToken)"/>:
/// the value, or the error; and the steps it took.</summary>
public sealed record FormulaResult(FormulaValue? Value, FormulaError? Error, int Steps)
{
    public bool IsSuccess => Error is null;
}

/// <summary>
/// FR-510, FR-511, FR-521, §4.117: the formula language's entry points, pure and deterministic. <see cref="Parse"/> and
/// <see cref="Check(string, IReadOnlyCollection{string}?)"/> run when a rule is saved (<c>FORMULA_SYNTAX</c>,
/// <c>FORMULA_UNKNOWN_NAME</c>, <c>FORMULA_LIMIT</c> with a position); <see cref="Evaluate(FormulaExpression, IReadOnlyDictionary{string, FormulaValue}, CancellationToken)"/>
/// runs at run time (<c>FORMULA_EVAL</c>, <c>FORMULA_LIMIT</c>). None of them throws for a bad formula or bad input: every
/// error is a result. Cancellation throws <see cref="OperationCanceledException"/>, as everywhere else.
/// </summary>
public static class Formula
{
    /// <summary>Parses <paramref name="source"/> (at most 2,000 characters, nesting at most 32 deep).</summary>
    public static FormulaParseResult Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            return new FormulaParseResult(FormulaParser.Parse(source), null);
        }
        catch (FormulaException e)
        {
            return new FormulaParseResult(null, e.Error);
        }
    }

    /// <summary>The save-time errors of <paramref name="source"/>: a syntax or limit error, else every unknown function or
    /// method, wrong argument count, and (when <paramref name="inputs"/> is given) every name that isn't a declared input or a
    /// macro variable. Empty when the formula is valid.</summary>
    public static IReadOnlyList<FormulaError> Check(string source, IReadOnlyCollection<string>? inputs = null)
    {
        var parsed = Parse(source);
        return parsed.Expression is null ? [parsed.Error!] : Check(parsed.Expression, inputs);
    }

    /// <inheritdoc cref="Check(string, IReadOnlyCollection{string}?)"/>
    public static IReadOnlyList<FormulaError> Check(FormulaExpression expression, IReadOnlyCollection<string>? inputs = null)
    {
        ArgumentNullException.ThrowIfNull(expression);
        return FormulaChecker.Check(expression, inputs);
    }

    /// <summary>Parses, checks (against the names in <paramref name="inputs"/>) and evaluates <paramref name="source"/>.</summary>
    public static FormulaResult Evaluate(string source, IReadOnlyDictionary<string, FormulaValue> inputs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var parsed = Parse(source);
        if (parsed.Expression is null)
        {
            return new FormulaResult(null, parsed.Error, 0);
        }

        var errors = Check(parsed.Expression, [.. inputs.Keys]);
        return errors.Count > 0 ? new FormulaResult(null, errors[0], 0) : Evaluate(parsed.Expression, inputs, cancellationToken);
    }

    /// <summary>Evaluates a parsed formula over <paramref name="inputs"/> (a missing optional input should be passed as
    /// <see cref="FormulaValue.Null"/>; a name not in the dictionary is <c>FORMULA_UNKNOWN_NAME</c>). Bounded by
    /// <see cref="FormulaLimits"/>; the result must be at most 256 KB as JSON.</summary>
    public static FormulaResult Evaluate(FormulaExpression expression, IReadOnlyDictionary<string, FormulaValue> inputs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(inputs);
        cancellationToken.ThrowIfCancellationRequested();
        return Evaluate(expression, inputs, new EvaluationBudget(cancellationToken));
    }

    /// <summary>Evaluates a parsed formula on a <paramref name="budget"/> shared by every formula of one rule evaluation
    /// (FR-521, §4.120); <see cref="FormulaResult.Steps"/> is the budget's total so far.</summary>
    /// <remarks>
    /// FR-618: <paramref name="maxResultBytes"/> raises the result bound for a value that is only read, never stored (a
    /// template's <c>each</c> list, held to the per-value bound instead).</remarks>
    internal static FormulaResult Evaluate(
        FormulaExpression expression, IReadOnlyDictionary<string, FormulaValue> inputs, EvaluationBudget budget, int maxResultBytes = FormulaLimits.MaxResultBytes)
    {
        try
        {
            var value = FormulaEvaluator.Evaluate(expression.Root, inputs, budget);
            if (value.ToJsonBytes(maxResultBytes) is null)
            {
                return new FormulaResult(null, new FormulaError(FormulaErrorCodes.Limit, $"the result is larger than {maxResultBytes / 1024} KB as JSON"), budget.Steps);
            }

            return new FormulaResult(value, null, budget.Steps);
        }
        catch (FormulaException e)
        {
            return Failed(e.Error);
        }
        catch (RegexMatchTimeoutException)
        {
            return Failed(new FormulaError(FormulaErrorCodes.Limit, "a pattern took too long"));
        }
        catch (InsufficientExecutionStackException)
        {
            return Failed(new FormulaError(FormulaErrorCodes.Limit, "the formula is nested too deeply"));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // FR-521: a formula error is a finding or a stage error, never an unhandled exception.
            return Failed(new FormulaError(FormulaErrorCodes.Eval, "the formula couldn't be evaluated: " + e.Message));
        }
    }

    private static FormulaResult Failed(FormulaError error) => new(null, error, 0);
}
