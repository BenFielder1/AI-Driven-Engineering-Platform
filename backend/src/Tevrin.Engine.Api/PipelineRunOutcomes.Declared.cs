using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-374, §4.83, §4.86 (0.9.0): recording a declared outcome. The metric comes from the run's pinned definition (FR-373);
/// <see cref="DeclaredOutcomeRecorder"/> resolves the target's current outputs (FR-396: an agent stage's, each fan-out
/// branch's, a handler stage's output version or a variants stage's selected variant) and the prediction at
/// <c>prediction.path</c> in each. The scores are stored with source <c>user:&lt;id&gt;</c>, and the run's current scores
/// for the metric are superseded in the same transaction (D-0.9.0-10). Active and completed runs both accept outcomes.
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

        var outcome = valid.Value.Outcome;
        var recorder = new DeclaredOutcomeRecorder(db);
        var scored = await recorder.ScoreAsync(run.Id, definition, outcome, valid.Value.Value, cancellationToken);
        if (scored.IsFailure)
        {
            return Result.Failure<OutcomeScoreDto>(scored.Error!);
        }

        IReadOnlyList<OutcomeScore> rows;
        bool superseded;
        try
        {
            // FR-396: every current score of the metric in the run is superseded first (so the partial unique index never
            // sees two per branch); a concurrent record of the same metric fails the second insert (409 CONFLICT).
            (rows, superseded) = await recorder.StoreAsync(
                new DeclaredOutcomeRecord(run.Id, valid.Value, DeclaredOutcomeRules.Source(userId), userId, now), scored.Value, cancellationToken);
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
        // FR-396: a fan-out metric stores one row per branch; the response is the first (the list endpoint has them all).
        return Result.Success(ToDto(rows[0], rows[0].ArtifactId is null ? null : await db.Artifacts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == rows[0].ArtifactId, cancellationToken)));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline run {PipelineRunId} recorded declared outcome {Metric} (superseded previous: {SupersededPrevious})")]
    private static partial void LogDeclaredRecorded(ILogger logger, Guid pipelineRunId, string metric, bool supersededPrevious);
}
