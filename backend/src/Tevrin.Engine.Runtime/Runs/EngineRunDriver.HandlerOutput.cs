using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// D-0.9.0-13 (0.9.0): a top-level handler stage's output. A handler that completes with
/// <see cref="StageHandlerResult.Output"/> on a stage that declares <c>output</c> has it stored as a new version of that
/// artifact, the way an agent stage's valid output is: checked against the artifact's JSON schema, numbered project-wide
/// (the run's own open drafts superseded, §4.10), locked at once for <c>approval: auto_lock</c> (else a draft for its
/// gate), with its content hash, and announced to the host's <see cref="IAgentStageHooks"/>. A backward move later
/// invalidates it like any other output (the cascade). A handler with no <c>output</c> keeps the 0.8.0 behaviour.
/// </summary>
public sealed partial class EngineRunDriver
{
    private async Task StoreHandlerOutputAsync(
        PipelineRun run,
        StageDefinition stage,
        StageExecution execution,
        ArtifactDefinition artifact,
        string content,
        CancellationToken cancellationToken,
        string? variant = null)
    {
        // A redelivery stores nothing more: the version's id is derived from the stage execution and the key, so the same
        // entry stores at most one version, whatever the clock, and a re-entry (a new execution) always stores its own.
        var id = OutputVersionId(execution.Id, artifact.Key);
        if (await db.Artifacts.AnyAsync(a => a.Id == id, cancellationToken))
        {
            return;
        }

        if (artifact is { Format: ArtifactFormat.Json, Schema: { } schema })
        {
            var packId = (await definitions.ResolveAsync(run.DefinitionHash, cancellationToken))?.PackId
                ?? throw new JobFailedException($"Pipeline run {run.Id} is pinned to a definition this build can't run.", transient: false, EngineErrorCodes.DefinitionUnavailable);
            var errors = schemas.Validate(packId, schema, content);
            if (errors.Count > 0)
            {
                // A handler is code: an output outside its schema is a bug, so the stage fails (no retry with feedback).
                throw new JobFailedException(
                    $"The {stage.Id} handler's {artifact.Key} doesn't match {schema}: {StageValidationRules.Findings([], errors)}",
                    transient: false,
                    EngineErrorCodes.Validation);
            }
        }

        var key = artifact.Key;
        var store = new EngineAgentStageStore(db);
        NewDraftPlan plan;
        if (variant is null)
        {
            plan = ArtifactRules.NewDraft(await store.VersionsAsync(run.ProjectId, key, cancellationToken));
            foreach (var draft in (await store.SubjectVersionsAsync(run, key, plan.SupersededVersions, cancellationToken))
                .Where(d => ArtifactRules.CanTransition(d.Status, ArtifactStatus.Superseded)))
            {
                draft.Status = ArtifactStatus.Superseded;
                await hooks.OnArtifactSupersededAsync(run, draft, plan.Version, cancellationToken);
            }
        }
        else
        {
            // FR-394: a follow-up's output is labelled (followup:<label>) and numbers its own label's versions in the run, as
            // an agent follow-up's does; it never supersedes the main flow's versions.
            var own = (await store.RunVariantsAsync(run, key, cancellationToken))
                .FirstOrDefault(a => string.Equals(a.Variant, variant, StringComparison.Ordinal));
            plan = new NewDraftPlan((own?.Version ?? 0) + 1, own?.Version, []);
        }

        var now = time.GetUtcNow();
        var autoLock = artifact.Approval == ArtifactApproval.AutoLock;
        var stored = new Artifact
        {
            Id = id,
            ProjectId = run.ProjectId,
            Type = key,
            Version = plan.Version,
            ParentVersion = plan.ParentVersion,
            Content = content,
            ContentHash = ContentHash.Compute(content),
            Status = autoLock ? ArtifactStatus.Locked : ArtifactStatus.Draft,
            ApprovedAt = autoLock ? now : null,
            CheckpointAtCreation = run.Checkpoint,
            ReleaseVersionId = AgentStageScope.ReleaseVersionOf(run),
            PipelineRunId = run.Id,
            Variant = variant,
            CreatedAt = now,
        };
        db.Artifacts.Add(stored);
        await hooks.OnArtifactCreatedAsync(run, stored, cancellationToken);

        // Saved now, so the stage's veto guards (and the next stage) read it.
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>D-0.9.0-13: the id of the output version a handler stage's execution stores for <paramref name="key"/>
    /// (derived, RFC 9562 version 8, as an agent run's id from its job).</summary>
    public static Guid OutputVersionId(Guid stageExecutionId, string key) => AgentRunRules.RunId(stageExecutionId, "handler-output:" + key);
}
