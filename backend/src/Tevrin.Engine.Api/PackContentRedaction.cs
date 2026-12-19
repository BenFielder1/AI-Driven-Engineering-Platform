using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-493, FR-500, §8 (1.0.0, M103): a run's view without its pack's content, for callers who may not read it
/// (<see cref="Hosting.IRunAccessPolicy.CanReadPackContentAsync"/>, and every app on the consumer API). An agent run
/// loses its input (the rendered prompt) and output text; a failed stage, agent run or map item keeps only its error's
/// code (<c>CODE: detail</c> → <c>CODE</c>), because the detail can quote a tool's URL or host. A message that doesn't start
/// with a code reads <see cref="AgentFailed"/>, <see cref="StageFailed"/> or <see cref="ItemFailed"/>. Pure.
/// </summary>
public static partial class PackContentRedaction
{
    public const string AgentFailed = "AGENT_FAILED";

    public const string StageFailed = "STAGE_FAILED";

    public const string ItemFailed = "ITEM_FAILED";

    /// <summary>The code an error starts with (the whole of it when it is one), else <paramref name="fallback"/>;
    /// <c>null</c> stays <c>null</c>.</summary>
    public static string? ErrorCode(string? error, string fallback)
    {
        if (error is null)
        {
            return null;
        }

        var match = LeadingCode().Match(error);
        return match.Success ? match.Groups["code"].Value : fallback;
    }

    public static PipelineTimelinePageDto Page(PipelineTimelinePageDto page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page with { Items = [.. page.Items.Select(Item)] };
    }

    public static PipelineTimelineItemDto Item(PipelineTimelineItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Kind switch
        {
            PipelineTimelineKind.AgentRun => item with
            {
                Input = null,
                InputTruncated = null,
                Output = null,
                OutputTruncated = null,
                Error = ErrorCode(item.Error, AgentFailed),
            },
            PipelineTimelineKind.StageEntered => item with { Error = ErrorCode(item.Error, StageFailed) },
            _ => item,
        };
    }

    /// <summary>
    /// FR-500, FR-360, §8: a gate without its pack's content: an <c>external_action</c> gate loses the handler and the
    /// request body it would send (the pack's request shape), and every gate keeps the rest. A <c>tool_approval</c> gate keeps
    /// its tool, tier, reason and redacted <c>arguments</c>: FR-359 and FR-364 make them what the Owner decides on, and they
    /// are the run's data the model chose, not the tool's definition (its URL and headers are never on the gate).
    /// </summary>
    public static PipelineGateDto Gate(PipelineGateDto gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        return gate.Payload is null ? gate : gate with { Payload = gate.Payload with { Handler = null, Payload = null } };
    }

    /// <summary>FR-612, FR-500: a page of agent runs without the feedback they were given, errors only as their code.</summary>
    public static PipelineAgentRunPageDto AgentRuns(PipelineAgentRunPageDto page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page with { Items = [.. page.Items.Select(RunSummary)] };
    }

    /// <summary>FR-612, FR-500: an agent run without its output, feedback and tool calls, its error only as its code.</summary>
    public static PipelineAgentRunDetailDto AgentRun(PipelineAgentRunDetailDto detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        return detail with { Run = RunSummary(detail.Run), Output = null, OutputTruncated = false, ToolCalls = [] };
    }

    private static PipelineAgentRunDto RunSummary(PipelineAgentRunDto run) =>
        run with { UserFeedback = null, Error = ErrorCode(run.Error, AgentFailed) };

    public static PipelineMapItemPageDto MapItems(PipelineMapItemPageDto page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page with { Items = [.. page.Items.Select(i => i with { Error = ErrorCode(i.Error, ItemFailed) })] };
    }

    /// <summary>A code (<c>A_B1</c>, 2–64 characters) alone, or followed by <c>:</c> and a detail.</summary>
    [GeneratedRegex(@"^(?<code>[A-Z][A-Z0-9_]{1,63})(?::.*)?\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex LeadingCode();
}
