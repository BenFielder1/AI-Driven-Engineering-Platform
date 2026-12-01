using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Outcomes;

namespace Tevrin.Engine.Domain.Pipelines;

public static partial class PipelineDefinitionValidator
{
    private sealed partial class Run
    {
        /// <summary>Max length of an outcome metric name (as a stored score's metric, FR-353).</summary>
        private const int MetricMaxLength = OutcomeScoring.MetricMaxLength;

        /// <summary>
        /// FR-373 (0.9.0): each <c>outcomes:</c> entry has a unique lower-case metric name (<c>DEF_OUTCOME_METRIC</c>) and a
        /// title; its <c>target.stage</c> is an agent stage with an output (FR-396: fan-out and variants too) or a handler stage
        /// with a JSON output, never a parallel group, map or conversation stage, and its
        /// <c>prediction.artifact</c> is that output, a JSON artifact, read at a dot-separated <c>path</c>
        /// (<c>DEF_OUTCOME_TARGET</c>); <c>probability_brier</c> needs <c>prediction</c> and <c>number</c> refuses it
        /// (<c>DEF_OUTCOME_KIND</c>).
        /// </summary>
        private void ValidateOutcomes()
        {
            var metrics = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < definition.Outcomes.Count; i++)
            {
                var outcome = definition.Outcomes[i];
                var path = $"outcomes[{i}]";
                if (string.IsNullOrEmpty(outcome.Metric))
                {
                    Add(DefinitionErrorCodes.OutcomeMetric, $"{path}.metric", "'metric' is required.");
                }
                else if (!NamePattern().IsMatch(outcome.Metric) || outcome.Metric.Length > MetricMaxLength)
                {
                    Add(DefinitionErrorCodes.OutcomeMetric, $"{path}.metric",
                        $"Metric '{outcome.Metric}' must be a lower-case name (letters, digits, '_' or '-') of at most {MetricMaxLength} characters.");
                }
                else if (!metrics.Add(outcome.Metric))
                {
                    Add(DefinitionErrorCodes.OutcomeMetric, $"{path}.metric", $"Metric '{outcome.Metric}' is declared more than once.");
                }

                if (string.IsNullOrWhiteSpace(outcome.Title))
                {
                    Add(DefinitionErrorCodes.Parse, $"{path}.title", "'title' is required.");
                }

                var stage = CheckOutcomeTarget(outcome, path);
                CheckOutcomeKind(outcome, path);
                if (outcome.Prediction is { } prediction)
                {
                    CheckPrediction(prediction, stage, path);
                }
            }
        }

        /// <summary>The target stage when it can be one (<see cref="DeclaredOutcomeTargets.KindOf"/>), else <c>null</c> (reported).</summary>
        private StageDefinition? CheckOutcomeTarget(OutcomeDefinition outcome, string path)
        {
            if (string.IsNullOrEmpty(outcome.TargetStage))
            {
                Add(DefinitionErrorCodes.OutcomeTarget, $"{path}.target.stage", "'target.stage' is required.");
                return null;
            }

            var stage = definition.FindAnyStage(outcome.TargetStage);
            if (stage is null)
            {
                Add(DefinitionErrorCodes.OutcomeTarget, $"{path}.target.stage", $"Outcome target '{outcome.TargetStage}' is not a stage.");
                return null;
            }

            // FR-396 (0.9.0): fan-out, variants and JSON-output handler stages may be targets too (§4.86).
            if (DeclaredOutcomeTargets.KindOf(stage, definition) is null)
            {
                Add(DefinitionErrorCodes.OutcomeTarget, $"{path}.target.stage",
                    $"Outcome target '{outcome.TargetStage}' must be an agent stage (plain, fan_out or variants) or a handler stage with a JSON output, not a parallel group, map, conversation or follow-up stage.");
                return null;
            }

            return stage;
        }

        private void CheckOutcomeKind(OutcomeDefinition outcome, string path)
        {
            switch (outcome.Kind)
            {
                case null:
                    Add(DefinitionErrorCodes.Parse, $"{path}.kind", "'kind' is required: probability_brier or number.");
                    break;
                case OutcomeScoreKind.ProbabilityBrier when outcome.Prediction is null:
                    Add(DefinitionErrorCodes.OutcomeKind, $"{path}.prediction", $"Outcome '{outcome.Metric}' is probability_brier, so it needs 'prediction: {{ artifact, path }}'.");
                    break;
                case OutcomeScoreKind.Number when outcome.Prediction is not null:
                    Add(DefinitionErrorCodes.OutcomeKind, $"{path}.prediction", $"Outcome '{outcome.Metric}' is a number, so it can't have a 'prediction'.");
                    break;
            }
        }

        private void CheckPrediction(OutcomePredictionDefinition prediction, StageDefinition? stage, string path)
        {
            if (string.IsNullOrEmpty(prediction.Artifact))
            {
                Add(DefinitionErrorCodes.OutcomeTarget, $"{path}.prediction.artifact", "'prediction.artifact' is required.");
            }
            else if (stage is not null && !string.Equals(prediction.Artifact, stage.Output, StringComparison.Ordinal))
            {
                Add(DefinitionErrorCodes.OutcomeTarget, $"{path}.prediction.artifact",
                    $"Prediction artifact '{prediction.Artifact}' must be the output of target stage '{stage.Id}' ('{stage.Output}').");
            }
            else if (stage is not null && definition.FindArtifact(prediction.Artifact) is { Format: not ArtifactFormat.Json })
            {
                Add(DefinitionErrorCodes.OutcomeTarget, $"{path}.prediction.artifact",
                    $"Prediction artifact '{prediction.Artifact}' must be a JSON artifact to read '{prediction.Path}' from.");
            }

            if (!DeclaredOutcomeRules.IsPath(prediction.Path))
            {
                Add(DefinitionErrorCodes.OutcomeTarget, $"{path}.prediction.path",
                    $"'prediction.path' must be a dot-separated JSON path such as 'interviewProbability', not '{prediction.Path}'.");
            }
        }
    }
}
