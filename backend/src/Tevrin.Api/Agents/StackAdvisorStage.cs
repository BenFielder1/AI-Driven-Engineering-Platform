using Tevrin.Api.Features.Analysis;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Jobs;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Jobs;

namespace Tevrin.Api.Agents;

/// <summary>
/// FR-642, FR-643, FR-645: the Stack Advisor's half of the <c>stack_analysis</c> job, for a version that asked for a
/// recommendation. Its inputs are the project's brief, the catalog, the names of the providers the Owners are connected to
/// (<see cref="StackConnectionReader"/>), and a rejected or earlier profile with the comment; it has no tools (there is no
/// code). The answer is checked by <see cref="StackAdvisor.CheckReply"/> (one corrective attempt, then
/// <c>STACK_PROFILE_INVALID</c>), its hosts are settled by code (§4.138), and it is stored as a <c>stack_profile</c> draft.
/// </summary>
public sealed class StackAdvisorStage(AgentJobInputs inputs, StackConnectionReader connections, ProjectStackService stacks)
{
    /// <summary>The run's request and the draft it writes; the caller adds the draft's event.</summary>
    public async Task<(AgentRunRequest Request, ArtifactAgentSpec Spec)> PrepareAsync(
        Project project, JobExecution job, LifecycleJobPayload payload, StackCatalog catalog, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(payload);
        var connected = await connections.ConnectedAsync(project.Id, cancellationToken);
        var vcs = await stacks.RepoHostAsync(project.Id, cancellationToken) ?? new StackVcsPick(StackPinning.GitHubVcs);
        var previous = await inputs.PreviousAsync(payload, SdlcArtifacts.StackProfile, cancellationToken);
        return Build(project, job, payload.Feedback, catalog, connected, vcs, previous);
    }

    /// <summary>The request and spec for these inputs (no reads).</summary>
    public static (AgentRunRequest Request, ArtifactAgentSpec Spec) Build(
        Project project, JobExecution job, string? feedback, StackCatalog catalog, IReadOnlySet<string> connected, StackVcsPick vcs, Artifact? previous)
    {
        var options = StackAdvisor.CatalogText(catalog);
        AgentRunRequest Request(string? text) => new()
        {
            ProjectId = project.Id,
            Agent = SdlcAgents.StackAdvisor,
            Job = job,
            Inputs = new Dictionary<string, string?>
            {
                ["PROJECT_NAME"] = project.Name,
                ["IDEA"] = project.Idea,
                ["CATALOG_OPTIONS"] = options,
                ["REPOSITORY_HOST"] = vcs.SelfManaged ? $"{vcs.Pack} (self-managed)" : vcs.Pack,
                ["CONNECTED_PROVIDERS"] = StackConnections.PromptText(connected),
                ["PREVIOUS_PROFILE"] = previous?.Content,
                [SdlcAgentRuns.FeedbackInput] = text,
            },
            InputArtifacts = previous is null ? [] : [AgentJobInputs.Ref(previous)],
            UserFeedback = text,
        };

        var spec = new ArtifactAgentSpec(
            SdlcArtifacts.StackProfile,
            text =>
            {
                var advice = StackAdvisor.CheckReply(text, catalog, vcs);
                if (advice.IsFailure)
                {
                    return Result.Failure<string>(advice.Error!);
                }

                var profile = StackAdvisor.ToProfile(advice.Value, catalog, vcs, connected);
                return Result.Success(StackProfile.Render(profile.Narrative, profile.Document));
            },
            (_, error) => Request(ArtifactAgentSpec.JoinFeedback(feedback, StackAdvisor.CorrectiveFeedback(error, catalog))));
        return (Request(feedback), spec);
    }
}
