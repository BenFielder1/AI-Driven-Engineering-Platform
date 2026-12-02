using System.Globalization;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Outcomes;

/// <summary>FR-396, §4.86 (0.9.0): what kind of stage a declared outcome targets, which decides what is scored.</summary>
public enum OutcomeTargetKind
{
    /// <summary>An agent stage: its newest current output, scored on its producer (no branch).</summary>
    Agent = 0,

    /// <summary>A fan-out stage: each branch's newest current output, on its producer, with the branch label.</summary>
    FanOut = 1,

    /// <summary>A handler stage with a JSON output: its newest current output version (no agent run).</summary>
    Handler = 2,

    /// <summary>A variants stage: the selected (promoted) variant, on its producer.</summary>
    Variants = 3,
}

/// <summary>FR-396: one output a declared outcome could score: its branch label (fan-out only), the output's content, and
/// the agent run that produced it or (handler targets) the artifact version itself.</summary>
public sealed record OutcomeTargetCandidate(string? Branch, string Content)
{
    public Guid? AgentRunId { get; init; }

    public Guid? ArtifactId { get; init; }
}

/// <summary>FR-396: one score to store: the branch, the target (agent run or artifact version), prediction and score.</summary>
public sealed record ScoredOutcome(string? Branch, Guid? AgentRunId, Guid? ArtifactId, double? Prediction, double Score);

/// <summary>
/// FR-395, FR-396, §4.86 (0.9.0): the pure target rules of declared outcomes. An agent, fan-out, variants or JSON-output
/// handler stage may be a target; a parallel group, map or conversation stage may not (<c>DEF_OUTCOME_TARGET</c>). A
/// fan-out metric is scored once per branch with a current output and a prediction (the others are skipped), and gives
/// <c>OUTCOME_TARGET_MISSING</c> only when every branch is skipped.
/// </summary>
public static class DeclaredOutcomeTargets
{
    /// <summary>Max length of a score's branch label (<c>outcome_scores.branch</c>).</summary>
    public const int BranchMaxLength = 100;

    /// <summary>The prefix of a <c>count</c> fan-out branch's score label: <c>sample-1</c> … <c>sample-n</c>.</summary>
    public const string SamplePrefix = "sample-";

    /// <summary>The prefix of a handler-recorded score's source: <c>stage:&lt;stageId&gt;</c> (FR-395).</summary>
    public const string StageSourcePrefix = "stage:";

    /// <summary>FR-395: the source a handler-recorded declared score is stored with.</summary>
    public static string StageSource(string stageId) => StageSourcePrefix + stageId;

    /// <summary>
    /// FR-396: the kind of target <paramref name="stage"/> is, or <c>null</c> when it can't be one: a parallel group, map or
    /// conversation stage, a follow-up stage, a stage without an output, a manual stage, or a handler stage whose output
    /// isn't JSON.
    /// </summary>
    public static OutcomeTargetKind? KindOf(StageDefinition stage, PipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(definition);
        // A follow-up stage's outputs are labelled followup:<…> and run after completion: never a target.
        if (stage is not { Output: not null, Parallel: null, Map: null, Conversation: null }
            || FollowUpRules.IsFollowUpStage(definition, stage.Id))
        {
            return null;
        }

        if (stage.Agent is not null)
        {
            return stage.Variants is not null ? OutcomeTargetKind.Variants
                : stage.FanOut is not null ? OutcomeTargetKind.FanOut
                : OutcomeTargetKind.Agent;
        }

        return stage.Handler is not null && definition.FindArtifact(stage.Output) is { Format: ArtifactFormat.Json }
            ? OutcomeTargetKind.Handler
            : null;
    }

    /// <summary>§4.86: a fan-out branch's score label: the agent key, or <c>sample-&lt;n&gt;</c> for a <c>count</c> branch
    /// (<c>#n</c>).</summary>
    public static string BranchLabel(FanOutBranch branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        if (branch.AgentKey is { } key)
        {
            return key;
        }

        return branch.Label.StartsWith(FanOutRules.CountPrefix, StringComparison.Ordinal)
            && int.TryParse(branch.Label.AsSpan(FanOutRules.CountPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? SamplePrefix + n.ToString(CultureInfo.InvariantCulture)
                : branch.Label;
    }

    /// <summary>
    /// §4.83, §4.86: the scores of recording <paramref name="value"/> for <paramref name="outcome"/> on the target's current
    /// outputs. A single target (agent, handler, variants) needs one candidate with a prediction, else
    /// <c>OUTCOME_TARGET_MISSING</c>. A fan-out scores every branch candidate with a prediction and skips the rest; when
    /// every branch is skipped, <c>OUTCOME_TARGET_MISSING</c>.
    /// </summary>
    public static Result<IReadOnlyList<ScoredOutcome>> Score(
        OutcomeDefinition outcome, OutcomeTargetKind kind, double value, IReadOnlyList<OutcomeTargetCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(candidates);
        if (kind != OutcomeTargetKind.FanOut)
        {
            if (candidates.Count == 0)
            {
                return Result.Failure<IReadOnlyList<ScoredOutcome>>(
                    DeclaredOutcomeRules.TargetMissing(outcome.Metric, $"stage '{outcome.TargetStage}' hasn't completed."));
            }

            var only = candidates[0];
            var prediction = DeclaredOutcomeRules.Prediction(outcome, only.Content);
            return prediction.IsFailure
                ? Result.Failure<IReadOnlyList<ScoredOutcome>>(prediction.Error!)
                : Result.Success<IReadOnlyList<ScoredOutcome>>([Scored(outcome, value, only with { Branch = null }, prediction.Value)]);
        }

        var scored = new List<ScoredOutcome>();
        foreach (var candidate in candidates)
        {
            var prediction = DeclaredOutcomeRules.Prediction(outcome, candidate.Content);
            if (prediction.IsSuccess)
            {
                scored.Add(Scored(outcome, value, candidate, prediction.Value));
            }
        }

        return scored.Count > 0
            ? Result.Success<IReadOnlyList<ScoredOutcome>>(scored)
            : Result.Failure<IReadOnlyList<ScoredOutcome>>(
                DeclaredOutcomeRules.TargetMissing(outcome.Metric, $"no branch of stage '{outcome.TargetStage}' has a current output with a prediction."));
    }

    /// <summary>
    /// FR-395: a handler's <see cref="StageHandlerResult.Outcomes"/>, each checked as a declared record is
    /// (<see cref="DeclaredOutcomeRules.Validate"/>), and no metric twice; the first problem fails them all with
    /// <c>VALIDATION</c> (the stage fails), naming the handler's stage.
    /// </summary>
    public static Result<IReadOnlyList<ValidDeclaredOutcome>> ValidateObservations(
        PipelineDefinition definition, string stageId, IReadOnlyList<OutcomeObservation> observations, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(observations);
        var valid = new List<ValidDeclaredOutcome>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var observation in observations)
        {
            var checkedOne = DeclaredOutcomeRules.Validate(
                definition, new DeclaredOutcomeInput(observation.Metric, observation.Value, observation.ObservedAt, observation.Note), now);
            if (checkedOne.IsFailure)
            {
                var error = checkedOne.Error!;
                return Result.Failure<IReadOnlyList<ValidDeclaredOutcome>>(
                    error with { Message = $"Stage '{stageId}' recorded an invalid outcome: {error.Message}" });
            }

            if (!seen.Add(checkedOne.Value.Outcome.Metric))
            {
                return Result.Failure<IReadOnlyList<ValidDeclaredOutcome>>(new DomainError(
                    EngineErrorCodes.Validation, $"Stage '{stageId}' recorded '{checkedOne.Value.Outcome.Metric}' more than once.")
                {
                    Field = "metric",
                });
            }

            valid.Add(checkedOne.Value);
        }

        return Result.Success<IReadOnlyList<ValidDeclaredOutcome>>(valid);
    }

    /// <summary>FR-395: a map item or reduce handler may not return outcomes (only a top-level or follow-up handler stage
    /// records them): the <c>VALIDATION</c> error when <paramref name="outcomes"/> isn't empty, else <c>null</c>.</summary>
    public static DomainError? RefusedInMap(string handler, IReadOnlyCollection<OutcomeObservation> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        return outcomes.Count == 0
            ? null
            : new DomainError(
                EngineErrorCodes.Validation,
                $"Handler '{handler}' returned outcomes in a map stage: outcomes are recorded by top-level or follow-up handler stages.");
    }

    private static ScoredOutcome Scored(OutcomeDefinition outcome, double value, OutcomeTargetCandidate candidate, double? prediction) =>
        new(candidate.Branch, candidate.AgentRunId, candidate.ArtifactId, prediction, DeclaredOutcomeRules.Score(outcome, value, prediction));
}
