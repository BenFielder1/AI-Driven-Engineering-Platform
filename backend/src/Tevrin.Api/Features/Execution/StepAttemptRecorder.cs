using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// D-V2-14: writes a step attempt's outcome to <c>execution_step_attempts</c> in the caller's unit of work, so the
/// history row is saved in the same transaction as the step's outcome (the caller saves). <see cref="StepAttemptRules"/>
/// numbers the row and makes a redelivered attempt update its row instead of adding a second one.
/// </summary>
public static class StepAttemptRecorder
{
    /// <summary>
    /// The run key of a step attempt's Code Generator run (the run id derives from the job id and this key). FR-632: its
    /// continuations are <c>:c1</c>, <c>:c2</c>, …. An attempt that starts again because the edits of its stored runs are gone
    /// (<see cref="StepWorkRules.MustRedo"/>) has <c>:r1</c>, <c>:r2</c>, … before that.
    /// </summary>
    public static string RunKey(Guid stepId, int attempt, int continuation = 0, int redo = 0)
    {
        var key = $"step-{stepId:N}-attempt-{attempt.ToString(CultureInfo.InvariantCulture)}";
        if (redo > 0)
        {
            key = $"{key}:r{redo.ToString(CultureInfo.InvariantCulture)}";
        }

        return continuation == 0 ? key : $"{key}:c{continuation.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>The redo that <paramref name="step"/>'s current attempt is in within job <paramref name="jobId"/>, from its stored runs.</summary>
    public static async Task<int> CurrentRedoAsync(TevrinDbContext db, Guid jobId, ExecutionStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(step);
        var runs = await db.AgentRuns.AsNoTracking().Where(r => r.StepId == step.Id).Select(r => r.Id).ToListAsync(cancellationToken);
        return StepWorkRules.CurrentRedo(redo => runs.Contains(AgentRunRules.RunId(jobId, RunKey(step.Id, step.Attempt, redo: redo))));
    }

    /// <summary>
    /// The newest agent run (FR-632: of its last continuation) of <paramref name="step"/>'s current attempt within job <paramref name="jobId"/>, if that run row
    /// exists (an attempt completed from an existing commit or interrupted before the provider call may have none).
    /// </summary>
    public static async Task<Guid?> AttemptRunIdAsync(TevrinDbContext db, Guid jobId, ExecutionStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(step);
        var redo = await CurrentRedoAsync(db, jobId, step, cancellationToken);
        List<Guid> newestFirst = [.. Enumerable.Range(0, step.Continuations + 1).Reverse().Select(c => AgentRunRules.RunId(jobId, RunKey(step.Id, step.Attempt, c, redo)))];
        var found = await db.AgentRuns.AsNoTracking().Where(r => newestFirst.Contains(r.Id)).Select(r => r.Id).ToListAsync(cancellationToken);
        return newestFirst.Where(found.Contains).Select(id => (Guid?)id).FirstOrDefault();
    }

    /// <summary>
    /// Records the outcome of <paramref name="step"/>'s current attempt. With <paramref name="keepExisting"/>, an outcome
    /// already recorded for the same run is left as it is (an interruption never overwrites a recorded outcome).
    /// </summary>
    public static async Task RecordAsync(
        TevrinDbContext db,
        ExecutionStep step,
        StepAttemptOutcome outcome,
        Guid? agentRunId,
        IEnumerable<GuardianViolation> violations,
        IEnumerable<GuardianViolation> warnings,
        IEnumerable<FileManifestEntry> producedFiles,
        DateTimeOffset now,
        CancellationToken cancellationToken,
        bool keepExisting = false)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(step);
        var recorded = await db.ExecutionStepAttempts.Where(a => a.StepId == step.Id).ToListAsync(cancellationToken);
        var slot = StepAttemptRules.Slot([.. recorded.Select(r => new RecordedAttempt(r.Attempt, r.AgentRunId))], agentRunId);
        ExecutionStepAttempt row;
        if (slot.Existing)
        {
            if (keepExisting)
            {
                return;
            }

            row = recorded.First(r => r.Attempt == slot.Attempt);
        }
        else
        {
            row = new ExecutionStepAttempt { StepId = step.Id, Attempt = slot.Attempt, CreatedAt = now };
            db.ExecutionStepAttempts.Add(row);
        }

        row.AgentRunId = agentRunId;
        row.Outcome = outcome;
        row.Violations = [.. violations];
        row.Warnings = [.. warnings];
        row.ProducedFiles = [.. producedFiles];
    }
}
