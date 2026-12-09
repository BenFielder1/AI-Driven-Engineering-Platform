using System.Text.RegularExpressions;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.ConsumerApi.Runs;

/// <summary>
/// FR-493 (1.0.0, M103): the timeline an app sees. Agent prompts and tool request details are never returned: an agent run's
/// entry keeps its status, timings and output artifact reference only (no model, prompt version, tokens, cost, feedback,
/// input or output, and an error only as its code). Other entries are the engine's.
/// </summary>
public static partial class ConsumerTimeline
{
    public static PipelineTimelinePageDto Sanitise(PipelineTimelinePageDto page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page with { Items = [.. page.Items.Select(Sanitise)] };
    }

    public static PipelineTimelineItemDto Sanitise(PipelineTimelineItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Kind != PipelineTimelineKind.AgentRun
            ? item
            : item with
            {
                Model = null,
                PromptVersion = null,
                InputTokens = null,
                OutputTokens = null,
                Cost = null,
                Feedback = null,
                Input = null,
                InputTruncated = null,
                Output = null,
                OutputTruncated = null,
                Error = item.Error is { } error && ErrorCode().IsMatch(error) ? error : item.Error is null ? null : "AGENT_FAILED",
            };
    }

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{1,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCode();
}
