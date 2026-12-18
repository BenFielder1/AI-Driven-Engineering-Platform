using System.Text.RegularExpressions;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Engine.Api;

/// <summary>FR-300, FR-303: timeline entries from their source rows.</summary>
public static class TimelineItems
{
    /// <summary>FR-303: the replay's cap on each agent run's input and output (as the Runs page's output cap).</summary>
    public const int MaxReplayTextLength = 200_000;

    /// <summary>FR-393: the cap on an agent run's <c>feedback</c> on the timeline and replay: twice the 4,000-character
    /// <c>route_reason</c> cap (<see cref="BackwardMoveFeedback.MaxRouteReasonLength"/>), leaving room for the cause line
    /// and any <c>validate</c> findings after it.</summary>
    public const int MaxFeedbackLength = 2 * BackwardMoveFeedback.MaxRouteReasonLength;

    public static TimelineKey KeyOf(PipelineTimelineItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new TimelineKey(item.At, item.Kind, item.Id);
    }

    public static PipelineTimelineItemDto Transition(PipelineTransitionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new PipelineTimelineItemDto
        {
            Id = row.Id,
            At = row.At,
            Kind = PipelineTimelineKind.Transition,
            FromStage = row.FromStage,
            ToStage = row.ToStage,
            TransitionKind = row.Kind,
            Checkpoint = row.Checkpoint,
            Reason = row.Reason,
        };
    }

    /// <summary>A stage execution, without a stage error (see the overload).</summary>
    public static PipelineTimelineItemDto Stage(StageExecution execution) => Stage(execution, error: null);

    /// <summary>
    /// A stage execution; <paramref name="error"/> is its stage error (<see cref="StageErrors"/>), the failed
    /// <c>stage.run</c> job's <c>CODE: detail</c>, redacted and capped as <see cref="ErrorOf"/> says.
    /// </summary>
    public static PipelineTimelineItemDto Stage(StageExecution execution, string? error)
    {
        ArgumentNullException.ThrowIfNull(execution);
        return new PipelineTimelineItemDto
        {
            Id = execution.Id,
            At = execution.EnteredAt,
            Kind = PipelineTimelineKind.StageEntered,
            StageId = execution.StageId,
            Iteration = execution.Iteration,
            Checkpoint = execution.Checkpoint,
            ExitedAt = execution.ExitedAt,
            Outcome = execution.Outcome,
            Branch = execution.Branch,
            Variant = execution.Variant,
            ItemIndex = execution.ItemIndex,
            ParentExecutionId = execution.ParentExecutionId,
            FollowUp = execution.FollowUp,
            VetoFindings = VetoFindingsOf(execution.VetoFindings),
            OutcomeNotes = VetoFindingsOf(execution.OutcomeNotes),
            Error = ErrorOf(error),
        };
    }

    /// <summary>One <c>stage.run</c> job of a run, as the timeline reads it (never the job's other columns).</summary>
    public sealed record StageJobRow(Guid Id, string Payload, JobStatus Status, string? LastError, DateTimeOffset CreatedAt);

    /// <summary>
    /// SPEC §6 (0.9.0): the stage errors of a run's stage executions, by execution id, from its <c>stage.run</c> jobs. A
    /// job's payload names the execution it drives (<see cref="StageRunPayload.StageExecutionId"/>; a follow-up check's
    /// is the check's own execution). The newest job of an execution decides: when it failed (<c>failed</c> or
    /// <c>dead</c>), its <c>LastError</c> (<c>CODE: detail</c>, e.g. <c>MARKET_DATA_NOT_FOUND: …</c>) is the
    /// execution's error; a later retry that is queued, running or succeeded clears it. Jobs of other runs are ignored.
    /// </summary>
    public static IReadOnlyDictionary<Guid, string> StageErrors(Guid runId, IEnumerable<StageJobRow> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return jobs
            .Select(j => (Job: j, Payload: StageRunPayload.Parse(j.Payload)))
            .Where(j => j.Payload is { } p && p.RunId == runId)
            .GroupBy(j => j.Payload!.StageExecutionId)
            .Select(g => g.OrderByDescending(j => j.Job.CreatedAt).ThenByDescending(j => j.Job.Id).First().Job)
            .Where(j => j.Status is JobStatus.Failed or JobStatus.Dead && !string.IsNullOrWhiteSpace(j.LastError))
            .ToDictionary(j => StageRunPayload.Parse(j.Payload)!.StageExecutionId, j => j.LastError!);
    }

    /// <summary>A stage error as the timeline shows it: secret-redacted and capped as an agent run's feedback is
    /// (<see cref="FeedbackOf"/>); <c>null</c> when blank.</summary>
    public static string? ErrorOf(string? stored) => FeedbackOf(stored);

    /// <summary>An agent run; with <paramref name="replay"/> its input and output text (FR-303).</summary>
    public static PipelineTimelineItemDto AgentRun(AgentRun run, bool replay)
    {
        ArgumentNullException.ThrowIfNull(run);
        var (input, inputCut) = Cap(replay ? run.Input : null);
        var (output, outputCut) = Cap(replay ? PipelineDtoMapper.OutputText(run.Output) : null);
        return new PipelineTimelineItemDto
        {
            Id = run.Id,
            At = run.CreatedAt,
            Kind = PipelineTimelineKind.AgentRun,
            AgentRunId = run.Id,
            StageId = run.Stage,
            AgentKey = run.AgentKey ?? run.Agent,
            AgentRunStatus = run.Status,
            Model = run.Model,
            PromptVersion = run.PromptVersion,
            InputTokens = run.InputTokens,
            OutputTokens = run.OutputTokens,
            Cost = run.CostEstimate,
            DurationMs = run.DurationMs,
            LatencyMs = run.LatencyMs,
            Error = run.Error,
            Feedback = FeedbackOf(run.UserFeedback),
            Input = input,
            InputTruncated = replay ? run.InputTruncated || inputCut : null,
            Output = output,
            OutputTruncated = replay ? outputCut : null,
            ItemIndex = run.ItemIndex,
            TurnIndex = run.TurnIndex,
            TurnRole = run.TurnRole,
            Usage = AgentRunUsageDto.Of(run),
        };
    }

    private static (string? Text, bool Cut) Cap(string? text) =>
        text is { Length: > MaxReplayTextLength } ? (text[..MaxReplayTextLength], true) : (text, false);

    /// <summary>
    /// FR-393: an agent run's stored feedback as the timeline shows it: secret-redacted as the recorded input is
    /// (<see cref="SecretRedaction.Redact"/>, D-0.7.0-16), then cut to <see cref="MaxFeedbackLength"/> characters on a
    /// character boundary with <c>…</c> appended; <c>null</c> when blank. Text far past the cap is dropped before
    /// redacting, so the patterns can't run into their timeout; if they do, the whole text is masked.
    /// </summary>
    public static string? FeedbackOf(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return null;
        }

        var precut = stored.Length > 2 * MaxFeedbackLength;
        string redacted;
        try
        {
            redacted = SecretRedaction.Redact(precut ? stored[..(2 * MaxFeedbackLength)] : stored);
        }
        catch (RegexMatchTimeoutException)
        {
            return SecretRedaction.Mask;
        }

        if (redacted.Length <= MaxFeedbackLength && !precut)
        {
            return redacted;
        }

        var cut = Math.Min(redacted.Length, MaxFeedbackLength);
        if (cut > 0 && char.IsHighSurrogate(redacted[cut - 1]))
        {
            cut--;
        }

        return redacted[..cut] + "…";
    }

    /// <summary>A gate's creation, or (<paramref name="decided"/>) its decision at <c>decidedAt</c>.</summary>
    public static PipelineTimelineItemDto Gate(ApprovalGate gate, bool decided)
    {
        ArgumentNullException.ThrowIfNull(gate);
        return new PipelineTimelineItemDto
        {
            Id = gate.Id,
            At = decided ? gate.DecidedAt ?? gate.CreatedAt : gate.CreatedAt,
            Kind = decided ? PipelineTimelineKind.GateDecided : PipelineTimelineKind.GateCreated,
            GateId = gate.Id,
            GateType = gate.Type,
            GateStatus = decided ? gate.Status : Domain.Gates.GateStatus.Pending,
            ArtifactId = gate.ArtifactId,
            Decision = decided ? gate.Decision : null,
            Comment = decided ? gate.Comment : null,
        };
    }

    internal static PipelineTimelineItemDto Artifact(ArtifactRow row) => new()
    {
        Id = row.Id,
        At = row.CreatedAt,
        Kind = PipelineTimelineKind.ArtifactVersion,
        ArtifactId = row.Id,
        ArtifactKey = row.Type,
        ArtifactVersion = row.Version,
        ArtifactStatus = row.Status,
        ContentHash = row.ContentHash,
        AgentRunId = row.AgentRunId,
        Variant = row.Variant,
        ItemIndex = row.ItemIndex,
    };

    /// <summary>FR-344: the stored veto findings (a JSON array of strings), or <c>null</c> when there are none or they
    /// can't be read.</summary>
    public static IReadOnlyList<string>? VetoFindingsOf(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return null;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(stored);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                ? [.. document.RootElement.EnumerateArray()
                    .Select(e => e.ValueKind == System.Text.Json.JsonValueKind.String ? e.GetString()! : e.GetRawText())]
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
