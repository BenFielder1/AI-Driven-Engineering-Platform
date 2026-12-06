using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>FR-515: how a computation ended: its artefact and outcomes are ready, it waits (<c>wait_when</c>), or the stage
/// fails (<c>fail_when</c>, or a run-time formula error).</summary>
public enum ComputeState
{
    Completed = 0,
    Waiting = 1,
    Failed = 2,
}

/// <summary>FR-515: one outcome a computation observed (its metric and value).</summary>
public sealed record ComputedOutcome(string Metric, decimal Value);

/// <summary>
/// FR-515: what a computation produced. <see cref="Output"/> is the artefact's JSON text (keys in declared order, in the
/// rule's format), or <c>null</c> when it has none or didn't complete; <see cref="Outcomes"/> the outcomes to record (none
/// unless completed). A failure has <see cref="Message"/> (<c>fail_when</c>'s message, or <c>&lt;rule key&gt;: &lt;error&gt;</c>)
/// and, for a formula error, <see cref="Error"/>.
/// </summary>
public sealed record ComputeRuleResult(ComputeState State, string? Output, IReadOnlyList<ComputedOutcome> Outcomes, int Steps, IReadOnlyList<RuleTraceEntry> Trace)
{
    public string? Message { get; init; }

    public FormulaError? Error { get; init; }

    /// <summary>The evaluation stopped on a bound (<c>FORMULA_LIMIT</c>, FR-521).</summary>
    public bool LimitHit => Error?.Code == FormulaErrorCodes.Limit;
}

/// <summary>
/// FR-515, FR-521 (1.0.0, §4.120): evaluates a computation, pure and deterministic. The <c>let</c> names in order, each once;
/// then <c>fail_when</c> (true: <see cref="ComputeState.Failed"/> with its message); then <c>wait_when</c> (true:
/// <see cref="ComputeState.Waiting"/>, no output and no outcomes); then the output, keys in declared order; then each outcome
/// whose <c>when</c> holds, skipping a metric in <c>scoredMetrics</c> (the run already has a current score for it, FR-395) —
/// its value must be a number. All formulas share one budget; a run-time formula error fails it with <c>FORMULA_EVAL</c> or
/// <c>FORMULA_LIMIT</c>. Nothing throws but cancellation.
/// </summary>
public static class ComputeRuleEvaluator
{
    public static ComputeRuleResult Evaluate(
        ComputeRule rule,
        JsonElement inputs,
        IReadOnlyDictionary<string, FormulaValue>? place,
        IReadOnlyCollection<string>? scoredMetrics,
        CancellationToken cancellationToken,
        RuleEvaluationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var (run, inputError) = RuleRun.Start(rule, inputs, place, cancellationToken, options);
        if (inputError is not null)
        {
            return Failed(rule, run, inputError);
        }

        try
        {
            foreach (var let in rule.Lets)
            {
                run.Set(let.Name, run.Evaluate(let.Formula));
            }

            if (rule.FailWhen is { } failure && run.Holds(failure.When))
            {
                return new ComputeRuleResult(ComputeState.Failed, null, [], run.Steps, run.Trace)
                {
                    Message = Cut(run.Message(failure.Message, "fail_when.message")),
                };
            }

            if (rule.WaitWhen is { } wait && run.Holds(wait))
            {
                return new ComputeRuleResult(ComputeState.Waiting, null, [], run.Steps, run.Trace);
            }

            var output = rule.Output is { } o ? run.Write(o.Value, o.Format) : null;
            var outcomes = new List<ComputedOutcome>();
            foreach (var outcome in rule.Outcomes)
            {
                if (scoredMetrics?.Contains(outcome.Metric) == true || (outcome.When is { } when && !run.Holds(when)))
                {
                    continue;
                }

                outcomes.Add(run.Evaluate(outcome.Value) is FormulaNumber n
                    ? new ComputedOutcome(outcome.Metric, n.Value)
                    : throw RuleRun.Wrong(outcome.Value, "an outcome's value must be a number"));
            }

            return new ComputeRuleResult(ComputeState.Completed, output, outcomes, run.Steps, run.Trace);
        }
        catch (RuleStopException e)
        {
            return Failed(rule, run, e.Error);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // FR-521: a formula error is a stage error, never an unhandled exception.
            return Failed(rule, run, new FormulaError(FormulaErrorCodes.Eval, e.Message));
        }
    }

    private static ComputeRuleResult Failed(ComputeRule rule, RuleRun run, FormulaError error) =>
        new(ComputeState.Failed, null, [], run.Steps, run.Trace) { Message = $"{rule.Key}: {error}", Error = error };

    private static string Cut(string message) =>
        message.Length > CheckRuleEvaluator.MaxMessageLength ? message[..(CheckRuleEvaluator.MaxMessageLength - 1)] + "…" : message;
}
