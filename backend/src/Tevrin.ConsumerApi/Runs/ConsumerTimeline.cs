using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.ConsumerApi.Runs;

/// <summary>
/// FR-493 (1.0.0, M103): the timeline an app sees. Agent prompts and tool request details are never returned: the pack
/// content is hidden as for anyone who didn't publish the pack (<see cref="PackContentRedaction"/>: no agent input or
/// output, and errors of agent runs and stages only as their code, since the detail can name a tool's host). An agent
/// run's entry also loses its model, prompt version, tokens, cost and feedback, keeping its status and timings.
/// </summary>
public static class ConsumerTimeline
{
    public static PipelineTimelinePageDto Sanitise(PipelineTimelinePageDto page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page with { Items = [.. page.Items.Select(Sanitise)] };
    }

    public static PipelineTimelineItemDto Sanitise(PipelineTimelineItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var hidden = PackContentRedaction.Item(item);
        return hidden.Kind != PipelineTimelineKind.AgentRun
            ? hidden
            : hidden with
            {
                Model = null,
                PromptVersion = null,
                InputTokens = null,
                OutputTokens = null,
                Cost = null,
                Usage = null,
                Feedback = null,
            };
    }
}
