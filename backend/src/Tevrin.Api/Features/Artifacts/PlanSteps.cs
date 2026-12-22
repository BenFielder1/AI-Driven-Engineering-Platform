using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;

namespace Tevrin.Api.Features.Artifacts;

/// <summary>FR-30: the execution steps of an approved plan.</summary>
public static class PlanSteps
{
    /// <summary>A <c>pending</c> execution step of a locked plan version.</summary>
    public static ExecutionStep New(Guid projectId, Guid releaseVersionId, Guid planArtifactId, PlanStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return new ExecutionStep
        {
            ProjectId = projectId,
            ReleaseVersionId = releaseVersionId,
            PlanArtifactId = planArtifactId,
            StepNumber = step.Number,
            Title = step.Title,
            Task = step.Task,
            DeclaredFiles = step.Files,
            Dependencies = step.Dependencies,
            UserInstructions = step.UserInstructions,

            // FR-76, FR-124: the agent that runs the step (generalist without a stack) and the requirements it covers; §4.23:
            // a migrated 0.2.0 plan's steps run as their mapped specialist and keep the 0.2.0 key as history.
            AgentKey = step.Agent,
            LegacyAgentKey = step.LegacyAgent,
            Covers = step.Covers,

            // FR-635: null when the plan doesn't have the field, which is not the same as an empty list.
            Sections = step.Sections,
            Reads = step.Read,
            Shared = step.Shared,
            Status = StepStatus.Pending,
            Attempt = 0,
        };
    }
}
