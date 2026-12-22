using System.Text.Json;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Api;

/// <summary>FR-612: an artifact version an agent run used as input (its key and version).</summary>
public sealed record PipelineAgentRunInputDto(string Key, int Version);

/// <summary>
/// FR-612 (1.1.0): an agent run of a pipeline run, for the Agent runs page (FR-23): which agent ran in which stage (for a
/// Build project the stage id is the phase) and step, on which provider and model, with which prompt template version and
/// input artifact versions; its status, provider attempts (FR-25), tokens, estimated cost in USD (0 when unknown: see
/// <c>usage.cost</c>, FR-605), duration and error. <c>userFeedback</c> is the feedback or answers the agent was given.
/// <c>agentKey</c> is the specialist that ran a plan step (FR-121); <c>presetId</c>/<c>presetVersion</c> are history
/// (FR-129). <c>toolCallCount</c> counts the repo tool calls (FR-71). From the host: <c>checkpoint</c> (the checkpoint it
/// ran at; <c>null</c> when it produced nothing that records one), <c>credentialLabel</c> (the LLM connection that paid,
/// <c>Label (••••a1b2)</c>, FR-79; never the key) and <c>legacyAgentKey</c> (§4.23).
/// </summary>
public sealed record PipelineAgentRunDto(
    Guid Id,
    Guid RunId,
    Guid? ReleaseVersionId,
    string Agent,
    string StageId,
    Guid? StepId,
    LlmProvider Provider,
    string Model,
    string PromptVersion,
    IReadOnlyList<PipelineAgentRunInputDto> InputArtifacts,
    string? UserFeedback,
    AgentRunStatus Status,
    int Attempts,
    int InputTokens,
    int OutputTokens,
    decimal CostEstimate,
    long DurationMs,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    int? Checkpoint,
    string? AgentKey,
    string? PresetId,
    string? PresetVersion,
    int ToolCallCount,
    string? CredentialLabel,
    string? LegacyAgentKey,
    AgentRunUsageDto Usage)
{
    /// <summary>FR-632: the agent run whose work this one carried on after it reached a limit; <c>null</c> for any other run.</summary>
    public Guid? ContinuationOf { get; init; }
}

/// <summary>FR-612: a page of a run's agent runs, newest first (<c>total</c> counts every match).</summary>
public sealed record PipelineAgentRunPageDto(IReadOnlyList<PipelineAgentRunDto> Items, int Page, int Limit, int Total);

/// <summary>FR-71: one repo tool call of an agent run (tool, arguments, bytes returned, whether cut, error code).</summary>
public sealed record PipelineToolCallDto(string Tool, JsonElement Arguments, int Bytes, bool Truncated, string? Error);

/// <summary>
/// FR-612: an agent run with its output. <c>output</c> is <c>null</c> until the run succeeds and is cut to the first
/// 200,000 characters (<c>outputTruncated</c>). <c>toolCalls</c> is its repo tool log (FR-71) and <c>warnings</c> what was
/// recorded on it (FR-70, FR-71, FR-162). <c>continuations</c> (0–5, FR-162) and <c>maxOutputTokens</c> (FR-160) are
/// <c>null</c> for runs that didn't record them. FR-500: where the caller may not read the run's pack content, the output,
/// feedback and tool calls are left out and the error is only its code.
/// </summary>
public sealed record PipelineAgentRunDetailDto(
    PipelineAgentRunDto Run,
    string? Output,
    bool OutputTruncated,
    IReadOnlyList<PipelineToolCallDto> ToolCalls,
    IReadOnlyList<string> Warnings,
    int? Continuations,
    int? MaxOutputTokens);
