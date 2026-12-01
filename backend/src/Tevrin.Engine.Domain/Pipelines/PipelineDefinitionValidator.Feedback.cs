namespace Tevrin.Engine.Domain.Pipelines;

public static partial class PipelineDefinitionValidator
{
    /// <summary>FR-351 (0.8.0): the feedback store's stage settings.</summary>
    private sealed partial class Run
    {
        /// <summary>
        /// FR-351: <c>feedback</c> needs an agent stage (<see cref="DefinitionErrorCodes.StageKind"/>) and a limit of 1–50;
        /// <c>writes_feedback</c> needs an output and a <c>from</c> field, and its agent must be one the pipeline declares
        /// (a stage's agent or an <c>agents:</c> binding, <see cref="DefinitionErrorCodes.FanOutAgent"/>). FR-397: a list's
        /// agent keys are distinct (<see cref="DefinitionErrorCodes.DuplicateId"/>).
        /// </summary>
        private void ValidateFeedback(StageDefinition stage, string path)
        {
            if (stage.Feedback is { } feedback)
            {
                if (stage.Agent is null)
                {
                    Add(DefinitionErrorCodes.StageKind, path + ".feedback", "'feedback' needs an agent stage.");
                }

                if (feedback.Limit is < FeedbackInjectionRules.MinLimit or > FeedbackInjectionRules.MaxLimit)
                {
                    Add(DefinitionErrorCodes.Parse, path + ".feedback.limit",
                        $"'limit' must be {FeedbackInjectionRules.MinLimit}–{FeedbackInjectionRules.MaxLimit}.");
                }
            }

            if (stage.WritesFeedback.Count == 0)
            {
                return;
            }

            if (string.IsNullOrEmpty(stage.Output))
            {
                Add(DefinitionErrorCodes.Parse, path + ".writes_feedback", "'writes_feedback' needs a stage with an output.");
            }

            // FR-397: one entry keeps the 0.8.0 paths; a list's entries are indexed, and an agent key appears once.
            var agents = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < stage.WritesFeedback.Count; i++)
            {
                var writes = stage.WritesFeedback[i];
                var at = stage.WritesFeedback.Count == 1 ? path + ".writes_feedback" : $"{path}.writes_feedback[{i}]";
                if (string.IsNullOrEmpty(writes.From))
                {
                    Add(DefinitionErrorCodes.Parse, at + ".from", "'from' is required.");
                }

                if (string.IsNullOrEmpty(writes.Agent))
                {
                    Add(DefinitionErrorCodes.Parse, at + ".agent", "An agent key is required.");
                }
                else if (!agents.Add(writes.Agent))
                {
                    Add(DefinitionErrorCodes.DuplicateId, at + ".agent", $"Agent '{writes.Agent}' is listed in 'writes_feedback' more than once.");
                }
                else if (!FeedbackInjectionRules.DeclaresAgent(definition, writes.Agent))
                {
                    Add(DefinitionErrorCodes.FanOutAgent, at + ".agent", $"Agent '{writes.Agent}' is not declared by any stage of the pipeline.");
                }
            }
        }
    }
}
