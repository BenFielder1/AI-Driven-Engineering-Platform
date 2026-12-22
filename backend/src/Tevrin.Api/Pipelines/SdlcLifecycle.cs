using Tevrin.Domain.Artifacts;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Pipelines;

/// <summary>
/// FR-292 (switch-over): every lifecycle decision in the app. Decisions run only on the engine
/// (<see cref="PipelineStateMachine"/> through <see cref="SdlcMachine"/>); with no valid SDLC definition they throw (fail
/// closed, D-0.7.0-28).
/// <para>
/// <b>Where state lives (FR-614).</b> A Build project's phase, status, checkpoint, approval mode and review counts are read
/// from and written to its current run (<see cref="BuildState"/>, <see cref="BuildRuns"/>), tracked in the caller's unit of
/// work: a move changes the run, and the run's <c>xmin</c> (with the project's, which every move touches) rejects a decision
/// made on a stale copy (409 <c>CONFLICT</c>). Nothing is copied to or from the <c>projects</c> columns any more.
/// </para>
/// <para>
/// <b>Pinning (FR-277).</b> A move decides with the definition the project's current run is pinned to
/// (<c>pipeline_runs.definition_hash</c>), resolved by <see cref="PipelineDefinitionResolver"/>: the registered definition,
/// else the stored canonical JSON. When this build can't run it, <see cref="PinnedAsync"/> fails with 409
/// <c>DEFINITION_UNAVAILABLE</c> and logs the missing names; reads never resolve it. A new run (project creation, a new
/// version) starts on <see cref="Definition"/>, the registry's current definition.
/// </para>
/// The review-loop position is the run's <c>review</c> loop counter (<see cref="BuildState.ReviewCycle"/>, M58c review notes).
/// </summary>
public sealed partial class SdlcLifecycle(PipelineRegistryHost registries, PipelineDefinitionCache definitions, ILogger<SdlcLifecycle> logger)
{
    /// <summary>The 409 message, as the pipeline-run gate route's.</summary>
    public const string DefinitionUnavailableMessage = "This run uses a pipeline definition this version of Tevrin can't run.";

    /// <summary>The registry's current valid SDLC definition, which new runs are pinned to (throws when there is none).</summary>
    public PipelineDefinition Definition => SdlcRunDefinition.Current(registries).Definition
        ?? throw new InvalidOperationException($"The '{SdlcPack.PipelineId}' pipeline definition is not valid.");

    /// <summary>The registry's current valid SDLC definition with its hash (new runs are pinned to it).</summary>
    public LoadedPipelineDefinition Current => SdlcRunDefinition.Current(registries);

    /// <summary>The review-loop position of <paramref name="project"/> held in <paramref name="state"/> (D-0.7.0-27,
    /// D-0.7.0-30, FR-14).</summary>
    public static ReviewLoopState LoopOf(Project project, BuildState state)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(state);
        return state.Loop(project.MaxReviewCycles);
    }

    /// <summary>The definition a run is pinned to, when registered; else the current one (recording a move's generic status,
    /// which every SDLC definition maps the same way).</summary>
    public PipelineDefinition DefinitionOf(PipelineRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return registries.GetRegistry().GetByHash(run.DefinitionHash)?.Definition ?? Definition;
    }

    /// <summary>A position on the current definition (pure decisions in tests).</summary>
    public SdlcRun OnCurrent(BuildState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var current = SdlcRunDefinition.Current(registries);
        var definition = current.Definition
            ?? throw new InvalidOperationException($"The '{SdlcPack.PipelineId}' pipeline definition is not valid.");
        return new SdlcRun(state.Lifecycle, definition, state.Run.Id, current.Hash!, state);
    }

    /// <summary>The project's lifecycle position, read from its run.</summary>
    public async Task<LifecycleState> StateAsync(TevrinDbContext db, Project project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(project);
        return (await db.StateAsync(project, cancellationToken)).Lifecycle;
    }

    /// <summary>
    /// FR-277: the project's lifecycle position and the definition its current run is pinned to, for a move. Fails with
    /// <c>DEFINITION_UNAVAILABLE</c> when the pinned definition is neither registered nor stored, or names a guard, handler or
    /// tool this build doesn't register (the missing names are logged).
    /// </summary>
    public async Task<Result<SdlcRun>> PinnedAsync(TevrinDbContext db, Project project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(project);
        var state = await db.StateAsync(project, cancellationToken);
        var run = state.Run;

        // A registered hash (every run started by this build) resolves without a database read.
        var resolved = await new PipelineDefinitionResolver(registries, db, definitions).ResolveAsync(run.DefinitionHash, cancellationToken);
        if (resolved is not { Available: true })
        {
            var missing = resolved is null
                ? "(the definition is neither registered nor stored)"
                : registries.Registry is { } registry
                    ? string.Join(", ", PipelineDefinitionResolver.MissingNames(registry, resolved.Definition, resolved.PackId))
                    : "(no pipeline registry)";
            LogDefinitionUnavailable(logger, project.Id, run.Id, run.DefinitionHash, missing);
            return Result.Failure<SdlcRun>(new DomainError(ErrorCodes.DefinitionUnavailable, DefinitionUnavailableMessage) { Details = [missing] });
        }

        return Result.Success(new SdlcRun(state.Lifecycle, resolved.Definition, run.Id, run.DefinitionHash, state));
    }

    /// <summary>
    /// <paramref name="run"/> (already pinned in this unit of work) after the moves applied since: the position its run now
    /// holds, so a follow-up move reads the run only once.
    /// </summary>
    public static SdlcRun Refresh(SdlcRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run with { State = run.Build.Lifecycle };
    }

    /// <summary>Applies <paramref name="move"/> to <paramref name="run"/> with its pinned definition.</summary>
    public static Result<PhaseTransition> Apply(SdlcRun run, Project project, Transition move, LifecycleSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(run);
        return SdlcMachine.Apply(run.State, move, snapshot, LoopOf(project, run.Build), run.Definition);
    }

    /// <summary>Applies <paramref name="move"/> to <paramref name="project"/>'s run (<c>DEFINITION_UNAVAILABLE</c> when its
    /// pinned definition can't run, FR-277).</summary>
    public async Task<Result<PhaseTransition>> ApplyAsync(
        TevrinDbContext db, Project project, Transition move, LifecycleSnapshot snapshot, CancellationToken cancellationToken)
    {
        var run = await PinnedAsync(db, project, cancellationToken);
        return run.IsFailure ? Result.Failure<PhaseTransition>(run.Error!) : Apply(run.Value, project, move, snapshot);
    }

    /// <summary>FR-12: advance <paramref name="project"/>'s <paramref name="run"/>, or name the gate it needs.</summary>
    public static Result<AdvanceOutcome> RequestAdvance(SdlcRun run, Project project, LifecycleSnapshot snapshot, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        return SdlcMachine.RequestAdvance(run.State, snapshot, LoopOf(project, run.Build), run.Definition, reason);
    }

    /// <summary>A new project's first run (FR-178, FR-641), on the current definition.</summary>
    public Result<LifecycleState> Start(StackSource source, bool baseHasCode) => SdlcMachine.Start(source, baseHasCode, Definition);

    /// <summary>§4.10, FR-60, FR-186: start a new release version of <paramref name="project"/> entering
    /// <paramref name="entering"/>; the new version's run starts on the current definition.</summary>
    public async Task<Result<PhaseTransition>> NewVersionAsync(
        TevrinDbContext db, Project project, Phase entering, LifecycleSnapshot snapshot, string? reason, CancellationToken cancellationToken) =>
        SdlcMachine.NewVersion(await StateAsync(db, project, cancellationToken), entering, snapshot, Definition, reason);

    /// <summary>§4.4, §4.54: approving <paramref name="approved"/> in <paramref name="run"/>'s current phase.</summary>
    public static InvalidationEffect CascadeEffect(string approved, SdlcRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return SdlcMachine.CascadeEffect(approved, run.State.Phase, run.Definition);
    }

    /// <summary>The phase an advance from <paramref name="run"/>'s phase enters, or <c>null</c> from the last.</summary>
    public static Phase? Next(SdlcRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return SdlcStages.Next(run.Definition, run.State.Phase);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "DEFINITION_UNAVAILABLE: project {ProjectId} run {PipelineRunId} is pinned to definition {DefinitionHash}, which this build can't run; missing: {MissingNames}")]
    private static partial void LogDefinitionUnavailable(ILogger logger, Guid projectId, Guid pipelineRunId, string definitionHash, string missingNames);
}

/// <summary>FR-277: a project's lifecycle position when it was read (<see cref="State"/>), the definition its current run is
/// pinned to, and the run's live state (<see cref="Build"/>, which moves write to).</summary>
public sealed record SdlcRun(LifecycleState State, PipelineDefinition Definition, Guid RunId, string DefinitionHash, BuildState Build);
