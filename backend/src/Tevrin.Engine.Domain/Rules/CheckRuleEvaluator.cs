using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-512, FR-521, §4.119 (1.0.0): evaluates a check rule over its input values, pure and deterministic. Checks run in
/// order; a check whose <c>when</c> isn't <c>true</c> is skipped; a per-item check goes through <c>over</c>'s items in
/// order, skipping those whose <c>where</c> isn't <c>true</c>. So findings come in check order, then document order.
/// Every formula of one evaluation shares one budget (1.1.0 §4.130: <see cref="FormulaLimits.MaxCheckRuleSteps"/> steps,
/// and §4.117's work), each item is a step, and the evaluation is
/// cancellable. A run-time formula error stops it (<see cref="CheckRuleResult.Error"/>, and the finding
/// <c>&lt;rule key&gt;: &lt;error&gt;</c>); nothing throws but cancellation: an input that can't be read (a JSON number out of
/// range) or any other failure is <c>FORMULA_EVAL</c>. Output is bounded too: each rendered message is charged to the work
/// budget and cut at <see cref="MaxMessageLength"/> characters, and the <see cref="MaxFindings"/>+1st finding stops the
/// evaluation with <c>FORMULA_LIMIT</c> (the findings so far kept).
/// <para>
/// A condition (<c>when</c>, <c>where</c>, <c>that</c>) holds only when it is <c>true</c>: <c>false</c> or <c>null</c>
/// doesn't, anything else is <c>FORMULA_EVAL</c>. A list parameter may be <c>null</c> (empty); a text parameter may be
/// <c>null</c> (empty text).
/// </para>
/// </summary>
public static partial class CheckRuleEvaluator
{
    /// <summary>The most findings one evaluation returns before it stops with <c>FORMULA_LIMIT</c>.</summary>
    public const int MaxFindings = 500;

    /// <summary>The longest finding message; a longer one is cut and ends with <c>…</c>.</summary>
    public const int MaxMessageLength = 1_000;

    /// <summary>Evaluates <paramref name="rule"/> over <paramref name="inputs"/> (a declared input missing from it is
    /// <c>null</c>; other names are ignored).</summary>
    public static CheckRuleResult Evaluate(
        CheckRule rule, IReadOnlyDictionary<string, FormulaValue> inputs, CancellationToken cancellationToken, RuleEvaluationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(inputs);
        cancellationToken.ThrowIfCancellationRequested();
        var values = rule.InputNames.ToDictionary(n => n, n => inputs.TryGetValue(n, out var v) ? v : FormulaValue.Null, StringComparer.Ordinal);
        var run = new Evaluation(rule, values, new EvaluationBudget(cancellationToken, FormulaLimits.MaxCheckRuleSteps), options ?? RuleEvaluationOptions.Default);
        return run.Execute();
    }

    /// <summary>Evaluates <paramref name="rule"/> over a JSON object of input values (the <c>DeclaredInputsFact</c> the
    /// engine resolves, or a tester's sample); anything but an object is no inputs.</summary>
    public static CheckRuleResult Evaluate(CheckRule rule, JsonElement inputs, CancellationToken cancellationToken, RuleEvaluationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var values = new Dictionary<string, FormulaValue>(StringComparer.Ordinal);
        if (inputs.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in rule.InputNames)
            {
                try
                {
                    values[name] = inputs.TryGetProperty(name, out var value) ? FormulaValue.FromJson(value) : FormulaValue.Null;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // An input that can't be read (a number out of range, JSON nested too deep) fails the rule, not the job.
                    var error = new FormulaError(FormulaErrorCodes.Eval, $"inputs.{name}: {e.Message}");
                    return new CheckRuleResult([$"{rule.Key}: {error}"], error, 0, []);
                }
            }
        }

        return Evaluate(rule, values, cancellationToken, options);
    }

    /// <summary>A run-time formula error, raised to stop the evaluation.</summary>
    private sealed class StopException(FormulaError error) : Exception(error.Message)
    {
        public FormulaError Error { get; } = error;
    }

    /// <summary>One evaluation of a rule.</summary>
    private sealed partial class Evaluation(CheckRule rule, IReadOnlyDictionary<string, FormulaValue> inputs, EvaluationBudget budget, RuleEvaluationOptions options)
    {
        private readonly List<string> _findings = [];
        private readonly List<RuleTraceEntry> _trace = [];
        private readonly Dictionary<RuleFormula, FormulaValue> _checkLevel = new(ReferenceEqualityComparer.Instance);

        public CheckRuleResult Execute()
        {
            FormulaError? error = null;
            try
            {
                foreach (var check in rule.Checks)
                {
                    _checkLevel.Clear();
                    if (check.When is { } when && !Holds(when, Scope(), null, "when"))
                    {
                        continue;
                    }

                    Run(check);
                }
            }
            catch (StopException e)
            {
                error = e.Error;
            }
            catch (FormulaException e)
            {
                error = e.Error;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                error = new FormulaError(FormulaErrorCodes.Eval, e.Message);
            }

            if (error is not null)
            {
                _findings.Add($"{rule.Key}: {error}");
            }

            return new CheckRuleResult([.. _findings], error, budget.Steps, [.. _trace]);
        }

        private void Run(CheckDefinition check)
        {
            switch (check.Kind)
            {
                case CheckKind.Require:
                    if (!Holds(check.Formula("that")!, Scope(), null, "that"))
                    {
                        Find(check, Scope(), null);
                    }

                    break;
                case CheckKind.Each:
                    ForEachItem(check, (scope, path) =>
                    {
                        if (!Holds(check.Formula("that")!, scope, path, "that"))
                        {
                            Find(check, scope, path);
                        }
                    });
                    break;
                case CheckKind.References:
                    References(check);
                    break;
                case CheckKind.Unique:
                    Unique(check);
                    break;
                case CheckKind.QuoteInSource:
                    ForEachItem(check, (scope, path) => QuoteInSource(check, scope, path));
                    break;
                case CheckKind.NumbersGrounded:
                    ForEachItem(check, (scope, path) => NumbersGrounded(check, scope, path));
                    break;
                case CheckKind.BannedPhrases:
                    BannedPhrases(check);
                    break;
                default:
                    Length(check);
                    break;
            }
        }

        /// <summary>Each item of <c>over</c> that passes <c>where</c>, with its scope (the item under <c>as</c>) and path.</summary>
        private void ForEachItem(CheckDefinition check, Action<RuleScope, string> body)
        {
            var items = List(check.Formula("over")!, Scope(), null, "over");
            for (var i = 0; i < items.Count; i++)
            {
                budget.Step(0);
                var path = RulePaths.Item(check.ItemPath, i);
                var scope = Scope((check.As!, items[i]));
                if (check.Formula("where") is { } where && !Holds(where, scope, path, "where"))
                {
                    continue;
                }

                body(scope, path);
            }
        }

        /// <summary>Adds the check's finding, its message rendered over <paramref name="scope"/> with <c>{path}</c> (the
        /// item's path, empty for a check-level finding) and <paramref name="values"/> (the kind's message values) laid over
        /// it.</summary>
        private void Find(CheckDefinition check, RuleScope scope, string? item, params (string Name, FormulaValue Value)[] values)
        {
            var messageScope = new RuleScope(scope, [
                new KeyValuePair<string, FormulaValue>(CheckKinds.PathValue, FormulaValue.FromText(item ?? string.Empty)),
                .. values.Select(v => new KeyValuePair<string, FormulaValue>(v.Name, v.Value))]);
            if (_findings.Count >= MaxFindings)
            {
                throw new StopException(new FormulaError(FormulaErrorCodes.Limit, $"the rule found more than {MaxFindings} problems"));
            }

            var text = new StringBuilder();
            foreach (var part in check.Message.Parts)
            {
                var piece = part.Formula is { } formula
                    ? MessageTemplate.Write(Evaluate(new RuleFormula(check.Path + ".message", formula.Expression), messageScope, item, cache: false))
                    : part.Text ?? string.Empty;
                budget.Charge(piece.Length, 0);
                text.Append(piece, 0, Math.Min(piece.Length, MaxMessageLength + 1 - text.Length));
                if (text.Length > MaxMessageLength)
                {
                    break;
                }
            }

            _findings.Add(check.Finding(text.Length > MaxMessageLength ? text.ToString(0, MaxMessageLength - 1) + "…" : text.ToString()));
        }

        /// <summary>The scope of a check-level formula: the inputs, with <paramref name="overlay"/> laid over them.</summary>
        private RuleScope Scope(params (string Name, FormulaValue Value)[] overlay) =>
            new(inputs, [.. overlay.Select(o => new KeyValuePair<string, FormulaValue>(o.Name, o.Value))]);

        private FormulaValue Evaluate(RuleFormula formula, IReadOnlyDictionary<string, FormulaValue> scope, string? item, bool cache = true)
        {
            var reuse = cache && !formula.UsesItem;
            if (reuse && _checkLevel.TryGetValue(formula, out var known))
            {
                return known;
            }

            var result = Formula.Evaluate(formula.Expression, scope, budget);
            if (options.Trace && _trace.Count < options.MaxTraceEntries)
            {
                _trace.Add(new RuleTraceEntry(formula.Path, reuse ? null : item, formula.Source, result.Value, result.Error));
            }

            if (result.Error is { } error)
            {
                throw new StopException(error with { Message = $"{formula.Path}: {error.Message}" });
            }

            if (reuse)
            {
                _checkLevel[formula] = result.Value!;
            }

            return result.Value!;
        }

        /// <summary>A condition: <c>true</c> holds; <c>false</c> or <c>null</c> doesn't; anything else stops.</summary>
        private bool Holds(RuleFormula formula, RuleScope scope, string? item, string name) =>
            Evaluate(formula, scope, item) switch
            {
                FormulaBoolean b => b.Value,
                FormulaNull => false,
                var other => throw Wrong(formula, $"'{name}' must be true or false, not {other.KindName}"),
            };

        /// <summary>A list; <c>null</c> is empty; with <paramref name="single"/>, one text is a list of it.</summary>
        private IReadOnlyList<FormulaValue> List(RuleFormula formula, RuleScope scope, string? item, string name, bool single = false) =>
            Evaluate(formula, scope, item) switch
            {
                FormulaList l => l.Items,
                FormulaNull => [],
                FormulaString s when single => [s],
                var other => throw Wrong(formula, $"'{name}' must be a list, not {other.KindName}"),
            };

        /// <summary>A text; <c>null</c> is empty.</summary>
        private string Text(RuleFormula formula, RuleScope scope, string? item, string name) =>
            Evaluate(formula, scope, item) switch
            {
                FormulaString s => s.Value,
                FormulaNull => string.Empty,
                var other => throw Wrong(formula, $"'{name}' must be text, not {other.KindName}"),
            };

        /// <summary>An optional number bound; <c>null</c> (or no formula) is no bound.</summary>
        private decimal? Bound(RuleFormula? formula, RuleScope scope, string? item, string name) =>
            formula is null ? null : Evaluate(formula, scope, item) switch
            {
                FormulaNumber n => n.Value,
                FormulaNull => null,
                var other => throw Wrong(formula, $"'{name}' must be a number, not {other.KindName}"),
            };

        private static StopException Wrong(RuleFormula formula, string message) =>
            new(new FormulaError(FormulaErrorCodes.Eval, $"{formula.Path}: {message}"));
    }
}
