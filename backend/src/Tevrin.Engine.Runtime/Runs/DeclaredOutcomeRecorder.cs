using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-374, FR-395, FR-396, §4.83, §4.86 (0.9.0): records a declared outcome on a run, for the outcomes endpoint (a user's
/// record) and the run driver (a handler's). It resolves the target's current outputs (an agent stage's newest, each
/// fan-out branch's newest, a handler stage's newest version, or a variants stage's promoted variant), scores them
/// (<see cref="DeclaredOutcomeTargets.Score"/>), and stores the scores, superseding every current score of the metric in
/// the run in the same transaction (D-0.9.0-10).
/// </summary>
public sealed class DeclaredOutcomeRecorder(IEngineDbContext db)
{
    /// <summary>§4.86: the scores recording <paramref name="value"/> for <paramref name="outcome"/> gives on the run's
    /// current outputs, or <c>OUTCOME_TARGET_MISSING</c>.</summary>
    public async Task<Result<IReadOnlyList<ScoredOutcome>>> ScoreAsync(
        Guid runId, PipelineDefinition definition, OutcomeDefinition outcome, double value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(outcome);
        if (definition.FindAnyStage(outcome.TargetStage) is not { Output: { } output } stage
            || DeclaredOutcomeTargets.KindOf(stage, definition) is not { } kind)
        {
            return Result.Failure<IReadOnlyList<ScoredOutcome>>(
                DeclaredOutcomeRules.TargetMissing(outcome.Metric, $"stage '{outcome.TargetStage}' has no output to score."));
        }

        var current = kind switch
        {
            OutcomeTargetKind.FanOut => await BranchOutputsAsync(runId, stage, output, cancellationToken),
            OutcomeTargetKind.Handler => await HandlerOutputAsync(runId, output, cancellationToken),
            _ => await ProducedOutputAsync(runId, stage.Id, output, cancellationToken),
        };

        // FR-20: an output that fails its integrity check is no target; a single target's gives OUTCOME_TARGET_MISSING, a
        // fan-out branch's is skipped like a branch without an output.
        var candidates = current.Where(c => c.IntegrityOk).Select(c => c.Candidate).ToList();
        if (kind != OutcomeTargetKind.FanOut && current.Count > 0 && candidates.Count == 0)
        {
            return Result.Failure<IReadOnlyList<ScoredOutcome>>(
                DeclaredOutcomeRules.TargetMissing(outcome.Metric, $"the output of stage '{stage.Id}' fails its integrity check."));
        }

        return DeclaredOutcomeTargets.Score(outcome, kind, value, candidates);
    }

    /// <summary>
    /// Stores <paramref name="scored"/> for <paramref name="record"/>'s metric on its run: every current declared score of
    /// the metric in the run is superseded first (so the partial unique index never sees two), then the new rows are
    /// inserted, in one transaction (the caller's, when one is open). A concurrent record of the same metric and branch
    /// fails the insert with a unique violation (<see cref="DbUpdateException"/>). Returns the stored rows and whether any
    /// earlier score was superseded.
    /// </summary>
    public async Task<(IReadOnlyList<OutcomeScore> Rows, bool Superseded)> StoreAsync(
        DeclaredOutcomeRecord record, IReadOnlyList<ScoredOutcome> scored, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(scored);
        var (runId, metric) = (record.PipelineRunId, record.Outcome.Outcome.Metric);
        var rows = scored.Select(s => Row(record, s)).ToList();
        var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            var current = await db.OutcomeScores
                .Where(s => s.PipelineRunId == runId && s.Metric == metric && s.MetricDeclared && s.SupersededAt == null)
                .ToListAsync(cancellationToken);
            foreach (var earlier in current)
            {
                earlier.SupersededAt = record.Now;
            }

            if (current.Count > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
            }

            db.OutcomeScores.AddRange(rows);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return (rows, current.Count > 0);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    private static OutcomeScore Row(DeclaredOutcomeRecord record, ScoredOutcome scored)
    {
        var (outcome, value, observedAt, note) = record.Outcome;
        return new OutcomeScore
        {
            Id = record.IdOf?.Invoke(scored.Branch) ?? Guid.CreateVersion7(),
            PipelineRunId = record.PipelineRunId,
            AgentRunId = scored.AgentRunId,
            ArtifactId = scored.ArtifactId,
            Metric = outcome.Metric,
            Kind = outcome.Kind ?? OutcomeScoreKind.Number,
            Value = value,
            Prediction = scored.Prediction,
            Score = scored.Score,
            ObservedAt = observedAt.ToUniversalTime(),
            Source = record.Source,
            CreatedBy = record.UserId,
            CreatedAt = record.Now,
            MetricDeclared = true,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            Branch = scored.Branch,
        };
    }

    /// <summary>§4.83: an agent (or variants) stage's newest current plain output and the agent run that produced it.</summary>
    private async Task<List<TargetOutput>> ProducedOutputAsync(Guid runId, string stageId, string output, CancellationToken cancellationToken)
    {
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
        return produced is null
            ? []
            : [new TargetOutput(new OutcomeTargetCandidate(null, produced.Content) { AgentRunId = produced.AgentRunId }, Ok(produced.Status, produced.Content, produced.ContentHash))];
    }

    /// <summary>§4.86: each fan-out branch's newest current output (labelled with its branch) and its producer, in branch order.</summary>
    private async Task<List<TargetOutput>> BranchOutputsAsync(Guid runId, StageDefinition stage, string output, CancellationToken cancellationToken)
    {
        var branches = FanOutRules.Branches(stage);
        var labels = branches.Select(b => b.Label).ToList();
        var stageId = stage.Id;
        var produced = await db.Artifacts.AsNoTracking()
            .Where(a => a.PipelineRunId == runId && a.Type == output && a.Variant != null && labels.Contains(a.Variant) && a.ItemIndex == null
                && (a.Status == ArtifactStatus.Draft || a.Status == ArtifactStatus.Locked) && a.AgentRunId != null)
            .Join(
                db.AgentRuns.AsNoTracking().Where(r => r.PipelineRunId == runId && r.Stage == stageId),
                a => a.AgentRunId,
                r => (Guid?)r.Id,
                (a, r) => new { a.Variant, AgentRunId = r.Id, a.Version, a.CreatedAt, a.Content, a.ContentHash, a.Status })
            .ToListAsync(cancellationToken);
        var outputs = new List<TargetOutput>();
        foreach (var branch in branches)
        {
            var newest = produced.Where(p => string.Equals(p.Variant, branch.Label, StringComparison.Ordinal))
                .OrderByDescending(p => p.Version).ThenByDescending(p => p.CreatedAt).FirstOrDefault();
            if (newest is not null)
            {
                outputs.Add(new TargetOutput(
                    new OutcomeTargetCandidate(DeclaredOutcomeTargets.BranchLabel(branch), newest.Content) { AgentRunId = newest.AgentRunId },
                    Ok(newest.Status, newest.Content, newest.ContentHash)));
            }
        }

        return outputs;
    }

    /// <summary>§4.86: a handler stage's newest current output version in the run (no agent run; the score targets the version).</summary>
    private async Task<List<TargetOutput>> HandlerOutputAsync(Guid runId, string output, CancellationToken cancellationToken)
    {
        var newest = await db.Artifacts.AsNoTracking()
            .Where(a => a.PipelineRunId == runId && a.Type == output && a.Variant == null && a.ItemIndex == null
                && (a.Status == ArtifactStatus.Draft || a.Status == ArtifactStatus.Locked) && a.AgentRunId == null)
            .OrderByDescending(a => a.Version).ThenByDescending(a => a.CreatedAt)
            .Select(a => new { a.Id, a.Content, a.ContentHash, a.Status })
            .FirstOrDefaultAsync(cancellationToken);
        return newest is null
            ? []
            : [new TargetOutput(new OutcomeTargetCandidate(null, newest.Content) { ArtifactId = newest.Id }, Ok(newest.Status, newest.Content, newest.ContentHash))];
    }

    private static bool Ok(ArtifactStatus status, string content, string hash) =>
        ArtifactRules.IntegrityOf(status, content, hash) == ArtifactIntegrity.Ok;

    private sealed record TargetOutput(OutcomeTargetCandidate Candidate, bool IntegrityOk);
}

/// <summary>FR-374, FR-395: one declared record to store: the run, the valid outcome, its source (<c>user:&lt;id&gt;</c> or
/// <c>stage:&lt;stageId&gt;</c>), the user (if any) and the time. <see cref="IdOf"/> derives each row's id from its branch
/// (a handler's record, so a redelivered job stores nothing twice); <c>null</c> gives fresh ids.</summary>
public sealed record DeclaredOutcomeRecord(Guid PipelineRunId, ValidDeclaredOutcome Outcome, string Source, Guid? UserId, DateTimeOffset Now)
{
    public Func<string?, Guid>? IdOf { get; init; }
}
