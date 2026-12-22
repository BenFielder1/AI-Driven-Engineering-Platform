using System.Text.Json;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// One step of an execution run (FR-57): number, title, the specialist that runs it (<c>agentKey</c>, FR-121; null for the
/// base Code Generator), status, attempt count, declared vs produced files, and the commit once accepted
/// (<c>commitUrl</c> is null for the Local provider). <c>legacyAgentKey</c> (§4.23): the 0.2.0 agent key a plan locked before
/// the upgrade named, which now runs as <c>agentKey</c>; null otherwise. FR-256, FR-259: <c>origin</c> (<c>plan</c> or
/// <c>build_fix</c>) and <c>buildCheckAttempt</c> (the attempt of the build check a build-fix step fixes; null for plan steps).
/// D-0.6.1-23: <c>buildCheckId</c> is that check's id (null for plan steps).
/// </summary>
public sealed record ExecutionStepSummaryDto(
    Guid Id,
    int Number,
    string Title,
    string? AgentKey,
    StepStatus Status,
    int Attempt,
    IReadOnlyList<DeclaredFileDto> DeclaredFiles,
    IReadOnlyList<FileManifestEntryDto> ProducedFiles,
    string? CommitSha,
    string? CommitUrl,
    string? LegacyAgentKey,
    StepOrigin Origin,
    int? BuildCheckAttempt,
    Guid? BuildCheckId)
{
    /// <summary>FR-632: how often the current attempt was continued in a new conversation after it reached a limit.</summary>
    public int Continuations { get; init; }

    /// <summary>FR-638: the tokens of all the step's agent runs, with the cached share of the input. <c>cachedShare</c> is
    /// <c>null</c> when a run that sent input didn't record how much of it was cached; the cache counts are over the runs that did.</summary>
    public AgentRunUsageDto Usage { get; init; } = AgentRunUsageDto.Of(0, null, null, 0, null);

    /// <summary>FR-638: the tool calls of all the step's agent runs (calls refused because a limit was reached don't count).</summary>
    public int ToolCallCount { get; init; }

    /// <summary>FR-638: why the step hasn't started; <c>null</c> when it has, starts next, or its plan isn't being executed.</summary>
    public StepWaitDto? Waits { get; init; }
}

/// <summary>
/// One execution run (FR-57): the steps of one plan version. <c>id</c> is the plan artifact's id. The development run is
/// the implementation plan's; a review-fix run is the optimisation plan of review <c>cycle</c>. A run of an invalidated
/// plan is <c>superseded</c> (status <c>superseded</c>, with <c>supersededReason</c>). <c>tokens</c> is input + output
/// tokens of the steps' agent runs; <c>commitCount</c> the steps committed. <c>complianceReportId</c> is the report whose
/// optimisation plan this is (null for the development run): cycle numbers restart after a rollback, report ids don't.
/// </summary>
public sealed record ExecutionRunDto(
    Guid Id,
    [WireEnum(typeof(SdlcArtifacts))] string PlanType,
    int PlanVersion,
    Guid ReleaseVersionId,
    int? Cycle,
    PlanRunStatus Status,
    bool Superseded,
    string? SupersededReason,
    int StepCount,
    int CompletedCount,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    int CommitCount,
    long Tokens,
    IReadOnlyList<ExecutionStepSummaryDto> Steps,
    Guid? ComplianceReportId);

/// <summary>The agent run of a step attempt (FR-57): agent, specialist key, model, tokens, duration and status.</summary>
public sealed record StepAttemptRunDto(
    Guid Id,
    [WireEnum(typeof(SdlcAgents))] string Agent,
    string? AgentKey,
    string Model,
    int InputTokens,
    int OutputTokens,
    long DurationMs,
    AgentRunStatus Status)
{
    /// <summary>FR-632: the run whose work this one carried on after it reached a limit; <c>null</c> for an attempt's first run.</summary>
    public Guid? ContinuationOf { get; init; }

    /// <summary>FR-631: the tool calls the run made (calls refused because a limit was reached don't count).</summary>
    public int ToolCallCount { get; init; }

    /// <summary>FR-638: the run's tokens with the cached share of the input.</summary>
    public AgentRunUsageDto Usage { get; init; } = AgentRunUsageDto.Of(0, null, null, 0, null);
}

/// <summary>
/// A repository tool call made during an agent run (FR-71): the tool name, its arguments as given by the model, the bytes
/// returned and whether the result was cut to the tool's limit. <c>error</c> is the code of a refused call
/// (<c>UNSAFE_PATH</c>, <c>TOOL_LIMIT</c>, <c>NOT_FOUND</c>, …), else <c>null</c>.
/// </summary>
public sealed record ToolCallDto(string Tool, JsonElement Arguments, int Bytes, bool Truncated, string? Error);

/// <summary>
/// One attempt of an execution step (FR-57): its outcome, the Guardian errors (<c>violations</c>) and <c>warnings</c>, the
/// files an accepted attempt committed, its agent run (null when the run row is gone) and its tool calls. FR-632: an attempt
/// that was continued has several runs (<c>conversations</c>, oldest first): <c>run</c> is the last, and <c>toolCalls</c> are
/// those of all of them, in order.
/// </summary>
public sealed record StepAttemptDto(
    int Attempt,
    StepAttemptOutcome Outcome,
    DateTimeOffset CreatedAt,
    IReadOnlyList<StepViolationDto> Violations,
    IReadOnlyList<StepViolationDto> Warnings,
    IReadOnlyList<FileManifestEntryDto> ProducedFiles,
    StepAttemptRunDto? Run,
    IReadOnlyList<ToolCallDto> ToolCalls)
{
    /// <summary>FR-632: the attempt's agent runs, oldest first: the first conversation and its continuations.</summary>
    public IReadOnlyList<StepAttemptRunDto> Conversations { get; init; } = [];

    /// <summary>FR-632: how often the attempt was continued.</summary>
    public int Continuations { get; init; }

    /// <summary>FR-631: the tool calls of all the attempt's runs (calls refused because a limit was reached don't count).</summary>
    public int ToolCallCount { get; init; }
}
