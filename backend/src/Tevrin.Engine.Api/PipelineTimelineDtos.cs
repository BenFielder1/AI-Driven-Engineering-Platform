using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-300, FR-303: one timeline entry. Every entry has <c>id</c> (its source row), <c>at</c> and <c>kind</c>; the other
/// fields belong to kinds:
/// <list type="bullet">
/// <item><c>transition</c>: <c>fromStage</c>, <c>toStage</c>, <c>transitionKind</c>, <c>checkpoint</c>, <c>reason</c>.</item>
/// <item><c>stage_entered</c>: <c>stageId</c>, <c>iteration</c>, <c>checkpoint</c>, <c>exitedAt</c>, <c>outcome</c>; FR-363:
/// <c>branch</c>, <c>variant</c>, <c>itemIndex</c>, <c>parentExecutionId</c>, <c>followUp</c> and <c>vetoFindings</c>; 0.9.0:
/// <c>error</c> when the stage failed.</item>
/// <item><c>agent_run</c>: <c>stageId</c>, <c>agentKey</c>, <c>agentRunStatus</c>, <c>model</c>, <c>promptVersion</c>,
/// tokens, <c>cost</c>, <c>durationMs</c>, <c>latencyMs</c>, <c>error</c>, FR-393: <c>feedback</c>; FR-363: <c>itemIndex</c>, <c>turnIndex</c>,
/// <c>turnRole</c>; in the replay also <c>input</c>, <c>inputTruncated</c>, <c>output</c> and <c>outputTruncated</c>.</item>
/// <item><c>gate_created</c> / <c>gate_decided</c>: <c>gateId</c>, <c>gateType</c>, <c>gateStatus</c>, <c>decision</c>,
/// <c>comment</c>.</item>
/// <item><c>artifact_version</c>: <c>artifactId</c>, <c>artifactKey</c>, <c>artifactVersion</c>, <c>artifactStatus</c>,
/// <c>contentHash</c>, <c>agentRunId</c>; FR-363: <c>variant</c> and <c>itemIndex</c>.</item>
/// </list>
/// </summary>
public sealed record PipelineTimelineItemDto
{
    public required Guid Id { get; init; }

    public required DateTimeOffset At { get; init; }

    public required PipelineTimelineKind Kind { get; init; }

    public string? FromStage { get; init; }

    public string? ToStage { get; init; }

    public string? TransitionKind { get; init; }

    public int? Checkpoint { get; init; }

    public string? Reason { get; init; }

    public string? StageId { get; init; }

    public int? Iteration { get; init; }

    public DateTimeOffset? ExitedAt { get; init; }

    public string? Outcome { get; init; }

    public string? AgentKey { get; init; }

    public AgentRunStatus? AgentRunStatus { get; init; }

    public string? Model { get; init; }

    public string? PromptVersion { get; init; }

    public int? InputTokens { get; init; }

    public int? OutputTokens { get; init; }

    // FR-605 (1.1.0): on an agent_run, null when the model's price is unknown (see usage.cost); left undocumented so the
    // consumer contract is unchanged.
    public decimal? Cost { get; init; }

    public long? DurationMs { get; init; }

    public long? LatencyMs { get; init; }

    /// <summary>On an <c>agent_run</c>, the agent run's error. SPEC §6 (0.9.0): on a <c>stage_entered</c>, the stage error
    /// when its newest <c>stage.run</c> job failed, as <c>CODE: detail</c> (e.g. <c>MARKET_DATA_NOT_FOUND: …</c>),
    /// secret-redacted and capped at 8,000 characters; <c>null</c> otherwise.</summary>
    public string? Error { get; init; }

    /// <summary>FR-393 (0.9.0): on an <c>agent_run</c>, the feedback the attempt was given (a backward move's
    /// <c>Sent back by …</c> / <c>Vetoed at …</c> block, a gate rejection's comment, <c>validate</c> findings),
    /// secret-redacted and at most 8,000 characters (<c>TimelineItems.MaxFeedbackLength</c>; a longer one is cut and ends in <c>…</c>); on the
    /// timeline and the replay. <c>null</c> when there was none, and on every other kind.</summary>
    public string? Feedback { get; init; }

    /// <summary>Replay only: the rendered prompt and messages, redacted (D-0.7.0-16); <c>null</c> for runs before 0.7.0.</summary>
    public string? Input { get; init; }

    /// <summary>Replay only: the stored input was capped (1 MB, D-0.7.0-16) or this response cut it at
    /// <see cref="TimelineItems.MaxReplayTextLength"/> characters.</summary>
    public bool? InputTruncated { get; init; }

    /// <summary>Replay only: the agent's output text (at most <see cref="TimelineItems.MaxReplayTextLength"/> characters).</summary>
    public string? Output { get; init; }

    /// <summary>Replay only: the output was cut at <see cref="TimelineItems.MaxReplayTextLength"/> characters.</summary>
    public bool? OutputTruncated { get; init; }

    public Guid? GateId { get; init; }

    public string? GateType { get; init; }

    public GateStatus? GateStatus { get; init; }

    public EscalationDecision? Decision { get; init; }

    public string? Comment { get; init; }

    public Guid? ArtifactId { get; init; }

    public string? ArtifactKey { get; init; }

    public int? ArtifactVersion { get; init; }

    public ArtifactStatus? ArtifactStatus { get; init; }

    public string? ContentHash { get; init; }

    public Guid? AgentRunId { get; init; }

    /// <summary>FR-343, FR-345, FR-363: the parallel or fan-out branch a stage execution ran in (a parallel branch's
    /// 0-based index, a fan-out's agent key or <c>#n</c>, a variant's <c>vn</c>); <c>null</c> outside a branch.</summary>
    public string? Branch { get; init; }

    /// <summary>FR-345, FR-349, FR-354, FR-363: a stage execution's or artifact version's variant label (<c>v1</c>…,
    /// a fan-out branch label, or a follow-up's <c>followup:&lt;duration&gt;</c>); <c>null</c> otherwise.</summary>
    public string? Variant { get; init; }

    /// <summary>FR-355, FR-363: the 0-based map item index of an item's stage execution, agent run or artifact version.</summary>
    public int? ItemIndex { get; init; }

    /// <summary>FR-355, FR-363: a map item's stage execution points at its map stage's execution.</summary>
    public Guid? ParentExecutionId { get; init; }

    /// <summary>FR-354, FR-363: the follow-up label (<c>followup:&lt;duration&gt;</c>) of a stage execution run after the
    /// run completed; <c>null</c> for the main flow.</summary>
    public string? FollowUp { get; init; }

    /// <summary>FR-344, FR-363: the veto findings (<c>&lt;check&gt;: &lt;reason&gt;</c>) of a stage execution a veto
    /// stopped; <c>null</c> otherwise.</summary>
    public IReadOnlyList<string>? VetoFindings { get; init; }

    /// <summary>FR-395 (0.9.0): on a stage execution, the declared outcomes its handler returned that couldn't be recorded
    /// (<c>OUTCOME_TARGET_MISSING: &lt;reason&gt;</c>); <c>null</c> when there are none.</summary>
    public IReadOnlyList<string>? OutcomeNotes { get; init; }

    /// <summary>FR-356, FR-363: a conversation turn's 1-based index and its participant's role.</summary>
    public int? TurnIndex { get; init; }

    /// <summary>FR-356, FR-363: the role of the participant who spoke the turn.</summary>
    public string? TurnRole { get; init; }

    /// <summary>FR-605 (1.1.0): on an <c>agent_run</c>, its tokens split into uncached, cached and written input, its cost
    /// (<c>null</c>: cost unknown) and cached share; <c>null</c> on every other kind. Left out when null, so the consumer host
    /// (which never fills it, FR-605) doesn't send it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AgentRunUsageDto? Usage { get; init; }
}

/// <summary>
/// FR-605, §4.134 (1.1.0): an agent run's usage. <c>inputTokens</c> counts every input token (as token budgets do):
/// <c>uncachedInputTokens</c> plus <c>cachedInputTokens</c> (read from the provider's prompt cache) plus
/// <c>cacheWriteTokens</c> (written to it); the last two are <c>null</c> on runs recorded before 1.1.0. <c>cost</c> is in USD,
/// <c>null</c> when the model's price is unknown ("cost unknown"). <c>cachedShare</c> is <c>cachedInputTokens / inputTokens</c>
/// (0 to 1, 4 decimals), <c>null</c> when no input was sent or the split wasn't recorded.
/// </summary>
public sealed record AgentRunUsageDto(
    int InputTokens,
    int UncachedInputTokens,
    int? CachedInputTokens,
    int? CacheWriteTokens,
    int OutputTokens,
    decimal? Cost,
    double? CachedShare)
{
    /// <summary>The usage of <paramref name="run"/> (<see cref="Tevrin.Engine.Domain.Llm.RunUsage.Of"/>).</summary>
    public static AgentRunUsageDto Of(AgentRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Of(run.InputTokens, run.CachedInputTokens, run.CacheWriteTokens, run.OutputTokens, run.CostEstimate);
    }

    /// <summary>The usage of a run's stored columns (for projections that don't load the run).</summary>
    public static AgentRunUsageDto Of(int inputTokens, int? cachedInputTokens, int? cacheWriteTokens, int outputTokens, decimal? cost)
    {
        var usage = Tevrin.Engine.Domain.Llm.RunUsage.Of(inputTokens, cachedInputTokens, cacheWriteTokens, outputTokens, cost);
        return new AgentRunUsageDto(
            usage.InputTokens, usage.UncachedInputTokens, usage.CachedInputTokens, usage.CacheWriteTokens, usage.OutputTokens, usage.Cost, usage.CachedShare);
    }
}

/// <summary>A page of a run's timeline (FR-300) or replay (FR-303); <c>next</c> is the cursor of the following page, or <c>null</c>.</summary>
public sealed record PipelineTimelinePageDto(IReadOnlyList<PipelineTimelineItemDto> Items, string? Next);
