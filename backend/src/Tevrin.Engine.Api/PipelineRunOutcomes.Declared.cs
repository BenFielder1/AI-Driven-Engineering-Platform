using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-374, §4.83 (0.9.0): recording a declared outcome. The metric comes from the run's pinned definition (FR-373); the
/// target is the agent run that produced the newest current (draft or locked) output of the outcome's <c>target.stage</c> in the run,
/// and the prediction the number at <c>prediction.path</c> in that output. The score is stored with source
/// <c>user:&lt;id&gt;</c>, and the run's current score for the metric is superseded in the same transaction
/// (D-0.9.0-10). Active and completed runs both accept outcomes.
/// </summary>
public sealed partial class PipelineRunOutcomes
{
    private const string UniqueViolation = "23505";

    private async Task<Result<OutcomeScoreDto>> CreateDeclaredAsync(
        PipelineRun run, CreateOutcomeScoreRequest request, Guid? userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // The declared metrics are the run's pinned definition's; one this build can't read is DEFINITION_UNAVAILABLE (409),
        // as on the other run endpoints. Recording runs no stage, so a resolved definition needn't be runnable here.
        if (await definitions.ResolveAsync(run.DefinitionHash, cancellationToken) is not { } resolved)
        {
            return Result.Failure<OutcomeScoreDto>(new DomainError(
                EngineErrorCodes.DefinitionUnavailable, "This run uses a pipeline definition this version of Tevrin can't run."));
        }

        var definition = resolved.Definition;
        var valid = DeclaredOutcomeRules.Validate(definition, new DeclaredOutcomeInput(request.Metric, request.Value, request.ObservedAt, request.Note), now);
        if (valid.IsFailure)
        {
            return Result.Failure<OutcomeScoreDto>(valid.Error!);
        }

        var (outcome, value, observedAt, note) = valid.Value;
        var target = await TargetAsync(run, definition, outcome, cancellationToken);
        if (target.IsFailure)
        {
            return Result.Failure<OutcomeScoreDto>(target.Error!);
        }

        var (agentRunId, content) = target.Value;
        var prediction = DeclaredOutcomeRules.Prediction(outcome, content);
        if (prediction.IsFailure)
        {
            return Result.Failure<OutcomeScoreDto>(prediction.Error!);
        }

        var row = new OutcomeScore
        {
            PipelineRunId = run.Id,
            AgentRunId = agentRunId,
            Metric = outcome.Metric,
            Kind = outcome.Kind ?? OutcomeScoreKind.Number,
            Value = value,
            Prediction = prediction.Value,
            Score = DeclaredOutcomeRules.Score(outcome, value, prediction.Value),
            ObservedAt = observedAt.ToUniversalTime(),
            Source = DeclaredOutcomeRules.Source(userId),
            CreatedBy = userId,
            CreatedAt = now,
            MetricDeclared = true,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };

        var superseded = false;
        try
        {
            // The earlier score is superseded first, so the partial unique index (one current declared score per run and
            // metric) never sees two; a concurrent record of the same metric fails the second insert (409 CONFLICT).
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var current = await db.OutcomeScores
                .Where(s => s.PipelineRunId == run.Id && s.Metric == outcome.Metric && s.MetricDeclared && s.SupersededAt == null)
                .ToListAsync(cancellationToken);
            foreach (var earlier in current)
            {
                earlier.SupersededAt = now;
            }

            if (current.Count > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
                superseded = true;
            }

            db.OutcomeScores.Add(row);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is DbException { SqlState: UniqueViolation })
        {
            return Result.Failure<OutcomeScoreDto>(new DomainError(
                EngineErrorCodes.Conflict, $"'{outcome.Metric}' was recorded for this run at the same time. Reload to see the latest.")
            { Field = "metric" });
        }

        // §8: one line per declared record (ids and the metric, never the note), and the request's span names the metric.
        Activity.Current?.SetTag(Runtime.EngineTelemetry.MetricTag, outcome.Metric);
        LogDeclaredRecorded(logger, run.Id, outcome.Metric, superseded);
        return Result.Success(ToDto(row, null));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline run {PipelineRunId} recorded declared outcome {Metric} (superseded previous: {SupersededPrevious})")]
    private static partial void LogDeclaredRecorded(ILogger logger, Guid pipelineRunId, string metric, bool supersededPrevious);

    /// <summary>§4.83: the agent run that produced the newest current output of the outcome's target stage, and that
    /// output's content; <c>OUTCOME_TARGET_MISSING</c> when the stage has none (or it fails its integrity check, FR-20).</summary>
    private async Task<Result<(Guid AgentRunId, string Content)>> TargetAsync(
        PipelineRun run, PipelineDefinition definition, OutcomeDefinition outcome, CancellationToken cancellationToken)
    {
        if (definition.FindAnyStage(outcome.TargetStage) is not { Output: { } output } stage)
        {
            return Result.Failure<(Guid, string)>(DeclaredOutcomeRules.TargetMissing(outcome.Metric, $"stage '{outcome.TargetStage}' has no output."));
        }

        var runId = run.Id;
        var stageId = stage.Id;
        var produced = await db.Artifacts.AsNoTracking()
            .Where(a => a.PipelineRunId == runId && a.Type == output && a.Variant == null && a.ItemIndex == null
                && (a.Status == ArtifactStatus.Draft || a.Status == ArtifactStatus.Locked) && a.AgentRunId != null)
            .Join(
                db.AgentRuns.AsNoTracking().Where(r => r.PipelineRunId == runId && r.Stage == stageId),
                a => a.AgentRunId,
                r => (Guid?)r.Id,
                (a, r) => new { AgentRunId = r.Id, a.Version, a.CreatedAt, a.Content, a.ContentHash, a.Status })
            .OrderByDescending(x => x.Version).ThenByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (produced is null)
        {
            return Result.Failure<(Guid, string)>(DeclaredOutcomeRules.TargetMissing(outcome.Metric, $"stage '{stageId}' hasn't completed."));
        }

        if (ArtifactRules.IntegrityOf(produced.Status, produced.Content, produced.ContentHash) != ArtifactIntegrity.Ok)
        {
            return Result.Failure<(Guid, string)>(DeclaredOutcomeRules.TargetMissing(outcome.Metric, $"the output of stage '{stageId}' fails its integrity check."));
        }

        return Result.Success((produced.AgentRunId, produced.Content));
    }
}
