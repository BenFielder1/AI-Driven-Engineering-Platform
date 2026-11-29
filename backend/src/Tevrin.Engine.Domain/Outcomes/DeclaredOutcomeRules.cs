using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Outcomes;

/// <summary>FR-374: a declared-metric request, <c>{ metric, value, observedAt?, note? }</c>, before validation.</summary>
public sealed record DeclaredOutcomeInput(string? Metric, double? Value, DateTimeOffset? ObservedAt, string? Note);

/// <summary>FR-374: a valid declared-metric request: its declaration, the value and when it was observed.</summary>
public sealed record ValidDeclaredOutcome(OutcomeDefinition Outcome, double Value, DateTimeOffset ObservedAt, string? Note);

/// <summary>
/// FR-373, FR-374, §4.83 (0.9.0): the pure rules of declared outcomes. The metric must be declared by the run's pinned
/// definition and a <c>probability_brier</c> value must be 0 or 1 (<c>VALIDATION</c>). The target is the agent run that
/// produced the newest current (draft or locked) output of <c>target.stage</c>; the prediction is the number at
/// <c>prediction.path</c> (dot-separated) in that output's JSON, in [0, 1], else <c>OUTCOME_TARGET_MISSING</c>. The score
/// is the Brier score (§4.74) for <c>probability_brier</c> and the value for <c>number</c>. Recording a metric again
/// supersedes the run's earlier score for it (D-0.9.0-10).
/// </summary>
public static class DeclaredOutcomeRules
{
    /// <summary>Max length of a note.</summary>
    public const int NoteMaxLength = 2000;

    /// <summary>The source a declared score is stored with: <c>user:&lt;id&gt;</c> (<c>user:unknown</c> without a user).</summary>
    public static string Source(Guid? userId) => $"user:{(userId is { } id ? id.ToString() : "unknown")}";

    /// <summary>The <c>OUTCOME_TARGET_MISSING</c> error (409): the run has no prediction to score for the outcome.</summary>
    public static DomainError TargetMissing(string metric, string reason) =>
        new(EngineErrorCodes.OutcomeTargetMissing, $"This run can't record '{metric}': {reason}") { Field = "metric" };

    /// <summary>FR-374: the declared request's problems as <c>VALIDATION</c> (every problem in the details), or the valid
    /// request with its declaration, <paramref name="now"/> standing in for a missing <c>observedAt</c>.</summary>
    public static Result<ValidDeclaredOutcome> Validate(PipelineDefinition definition, DeclaredOutcomeInput input, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        string? field = null;
        void Add(string name, string message)
        {
            field ??= name;
            problems.Add(message);
        }

        var outcome = definition.FindOutcome(input.Metric?.Trim());
        if (string.IsNullOrWhiteSpace(input.Metric))
        {
            Add("metric", "metric is required.");
        }
        else if (outcome is null)
        {
            Add("metric", definition.Outcomes.Count == 0
                ? $"Pipeline '{definition.Pipeline}' declares no outcomes, so '{input.Metric}' needs the free-form body (target, kind, source)."
                : $"'{input.Metric}' is not a declared outcome of '{definition.Pipeline}' (declared: {string.Join(", ", definition.Outcomes.Select(o => o.Metric))}).");
        }

        if (input.Value is not { } value || !double.IsFinite(value))
        {
            Add("value", "value is required and must be a finite number.");
        }
        else if (outcome?.Kind == OutcomeScoreKind.ProbabilityBrier && value is not (0 or 1))
        {
            Add("value", $"value must be 0 or 1 for '{outcome.Metric}' (probability_brier).");
        }

        if (input.Note is { Length: > NoteMaxLength })
        {
            Add("note", $"note is at most {NoteMaxLength} characters.");
        }

        if (problems.Count > 0)
        {
            return Result.Failure<ValidDeclaredOutcome>(new DomainError(EngineErrorCodes.Validation, problems[0])
            {
                Field = field,
                Details = problems,
            });
        }

        return Result.Success(new ValidDeclaredOutcome(outcome!, input.Value!.Value, input.ObservedAt ?? now, input.Note));
    }

    /// <summary>
    /// §4.83: the prediction of <paramref name="outcome"/> in its target's output <paramref name="content"/>: the number at
    /// <c>prediction.path</c>, in [0, 1]; <c>null</c> for a <c>number</c> outcome. A missing, non-numeric or out-of-range
    /// value gives <c>OUTCOME_TARGET_MISSING</c>.
    /// </summary>
    public static Result<double?> Prediction(OutcomeDefinition outcome, string content)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(content);
        if (outcome.Prediction is not { } prediction)
        {
            return Result.Success<double?>(null);
        }

        return ValueAt(content, prediction.Path) switch
        {
            null => Result.Failure<double?>(TargetMissing(outcome.Metric, $"its prediction '{prediction.Artifact}.{prediction.Path}' is missing.")),
            { } p when !double.IsFinite(p) || p < 0 || p > 1 =>
                Result.Failure<double?>(TargetMissing(outcome.Metric, $"its prediction '{prediction.Artifact}.{prediction.Path}' is {p}, outside [0, 1].")),
            { } p => Result.Success<double?>(p),
        };
    }

    /// <summary>The score of <paramref name="value"/> against <paramref name="prediction"/>: the Brier score for a
    /// <c>probability_brier</c> outcome, else the value.</summary>
    public static double Score(OutcomeDefinition outcome, double value, double? prediction)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return outcome.Kind == OutcomeScoreKind.ProbabilityBrier && prediction is { } p ? OutcomeScoring.Brier(p, value) : value;
    }

    /// <summary>Whether <paramref name="path"/> is a dot-separated path of non-empty segments (e.g. <c>fit.interviewProbability</c>).</summary>
    public static bool IsPath(string? path) =>
        !string.IsNullOrEmpty(path) && path.Split('.').All(s => s.Length > 0 && s.Trim().Length == s.Length);

    /// <summary>The number at the dot-separated <paramref name="path"/> of the JSON <paramref name="content"/> (a segment
    /// of digits also indexes an array), or <c>null</c> when the JSON doesn't parse or the value is missing or not a
    /// number.</summary>
    public static double? ValueAt(string content, string path)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!IsPath(path))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            var element = document.RootElement;
            foreach (var segment in path.Split('.'))
            {
                if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(segment, out var child))
                {
                    element = child;
                }
                else if (element.ValueKind == JsonValueKind.Array && int.TryParse(segment, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index)
                    && index < element.GetArrayLength())
                {
                    element = element[index];
                }
                else
                {
                    return null;
                }
            }

            return element.ValueKind == JsonValueKind.Number ? element.GetDouble() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
