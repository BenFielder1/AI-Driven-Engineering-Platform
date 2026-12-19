using Tevrin.Api.Jobs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Review;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Lifecycle;

/// <summary>
/// Writes an applied lifecycle move (a <see cref="PhaseTransition"/> the engine decided, FR-292) into the current unit of
/// work: the phase, status and checkpoint on the project's current run (FR-614, <see cref="BuildState"/>), the
/// <c>state_transitions</c> row, the <c>PHASE_CHANGED</c> event and, for a forward move, the entered stage's
/// <c>enqueue_on_enter</c> job (<see cref="PhaseTransition.EnqueueOnEnter"/>). Nothing is saved here: the
/// caller's single <c>SaveChanges</c> commits it all in one transaction, guarded by the run's and the project's <c>xmin</c>
/// (FR-11, §4.9).
/// </summary>
public sealed class LifecycleWriter(TevrinDbContext db, JobEnqueuer jobs, Pipelines.SdlcLifecycle lifecycle)
{
    /// <summary>The <c>GATE_CREATED</c> payload property holding the advance reason (FR-12).</summary>
    public const string GateCreatedReasonKey = "reason";

    public async Task ApplyAsync(Project project, PhaseTransition transition, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(transition);

        var state = await db.StateAsync(project, cancellationToken);
        state.MoveTo(new LifecycleState(transition.To, transition.Status, transition.Version), lifecycle.DefinitionOf(state.Run), now);
        project.UpdatedAt = now;
        if (transition.ClearsReviewState)
        {
            state.ClearReviewState();
        }

        if (transition.ClearsExecutionPause)
        {
            project.ExecutionPaused = false;
        }

        // §4.10: the transition belongs to the project's current release version (a new version's row is set on the project
        // by the caller before this runs). The stamping interceptor only fills it if a caller left it unset.
        var releaseVersionId = project.CurrentReleaseVersionId ?? Guid.Empty;
        db.StateTransitions.Add(new StateTransition
        {
            ProjectId = project.Id,
            ReleaseVersionId = releaseVersionId,
            FromPhase = transition.From,
            ToPhase = transition.To,
            Actor = actor,
            Reason = transition.Reason,
            Checkpoint = transition.Version,
            Kind = transition.Kind,
            CreatedAt = now,
        });
        db.AddEvent(
            EventTypes.PhaseChanged,
            project.Id,
            new
            {
                from = transition.From,
                to = transition.To,
                status = transition.Status,
                checkpoint = transition.Version,
                releaseVersionId = project.CurrentReleaseVersionId,
                kind = transition.EventKind,
                reason = transition.Reason,
            },
            actor,
            now);

        if (transition.EnqueueOnEnter is { } jobType)
        {
            await jobs.EnqueueAsync(
                jobType,
                new LifecycleJobPayload(project.Id, transition.Version, LifecycleJobPayload.StageEntered),
                project.Id,
                cancellationToken,
                now);
            if (transition.To == Phase.Release)
            {
                // FR-42: the release attempt is visible (in progress) from the moment the release job is queued.
                await Features.Release.ReleaseRecords.AddAttemptAsync(
                    db, project, Features.Release.ReleaseRecords.StageEntered, actor, now, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Adds a pending gate and its <c>GATE_CREATED</c> event; touches the project so its <c>xmin</c> guards the change.
    /// <paramref name="reason"/> is the reason given with the advance that needed the gate (FR-12); it is kept in the event
    /// payload so approving the gate can record it on the transition (<see cref="GateCreatedReasonKey"/>).
    /// </summary>
    /// <remarks>
    /// <paramref name="blockedStep"/> is the step whose fourth rejection raised an escalation gate (FR-33); the payload then
    /// records <c>stepId</c>, <c>stepNumber</c> and <c>escalationReason = step_blocked</c>, which the gate list reads back
    /// (no gate column is needed).
    /// </remarks>
    /// <remarks>
    /// <paramref name="escalationReason"/> is the §4.5 reason of an escalation raised by a review (FR-39); it is recorded as
    /// <c>escalationReason</c> in the payload.
    /// </remarks>
    public ApprovalGate AddGate(
        Project project,
        BuildState state,
        string type,
        Guid? artifactId,
        string actor,
        DateTimeOffset now,
        string? reason = null,
        ExecutionStep? blockedStep = null,
        EscalationReason? escalationReason = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(state);
        var gate = new ApprovalGate
        {
            ProjectId = project.Id,
            ReleaseVersionId = project.CurrentReleaseVersionId ?? Guid.Empty,
            Type = type,
            ArtifactId = artifactId,
            Status = GateStatus.Pending,
            CreatedAt = now,
        };
        db.ApprovalGates.Add(gate);
        project.UpdatedAt = now;
        object payload = blockedStep is null
            ? escalationReason is { } review
                ? new { gateId = gate.Id, type, artifactId, checkpoint = state.Checkpoint, reason, escalationReason = review }
                : new { gateId = gate.Id, type, artifactId, checkpoint = state.Checkpoint, reason }
            : new
            {
                gateId = gate.Id,
                type,
                artifactId,
                checkpoint = state.Checkpoint,
                reason,
                escalationReason = EscalationReason.StepBlocked,
                stepId = blockedStep.Id,
                stepNumber = blockedStep.StepNumber,
            };
        db.AddEvent(EventTypes.GateCreated, project.Id, payload, actor, now);
        if (type == SdlcGates.PreRelease)
        {
            // FR-84: merge readiness is checked when the pre-release gate is created (stored for the gate and Release page).
            jobs.Enqueue(SdlcJobTypes.MergeReadiness, new Features.Git.MergeReadinessJobPayload(project.Id, gate.Id), project.Id, now);
        }

        return gate;
    }
}
