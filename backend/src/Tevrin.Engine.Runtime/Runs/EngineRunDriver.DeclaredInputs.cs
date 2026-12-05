using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Stages;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-509 (1.0.0): declared inputs in the run driver. A guard (<c>requires</c>, <c>veto</c>, <c>conversation.stop</c>,
/// <c>aggregate.disagreement</c>) or handler (a handler stage, a follow-up, <c>map</c>, <c>reduce</c>) that declares
/// <c>inputs:</c> gets them as one <see cref="DeclaredInputsFact"/> beside the facts it got before; one that declares none
/// gets exactly what it got before. A missing required input fails the stage with <c>SOURCE_ARTIFACT_MISSING</c>.
/// </summary>
public sealed partial class EngineRunDriver
{
    /// <summary><paramref name="facts"/> with <paramref name="inputs"/> resolved (unchanged when <c>null</c>).</summary>
    private Task<FactBag> WithInputsAsync(
        PipelineRun run, PipelineDefinition definition, StageDefinition stage, DeclaredInputs? inputs, StageOutputFact? output, FactBag facts, CancellationToken cancellationToken) =>
        inputs is null
            ? Task.FromResult(facts)
            : new InputResolver(new EngineDeclaredInputsStore(db), time).WithInputsAsync(run, definition, stage, inputs, output, facts, cancellationToken);

    /// <summary>A handler's base facts: the job it runs in (<see cref="StageJobFact"/>) and its declared inputs.</summary>
    private Task<FactBag> JobFactsAsync(
        JobExecution job, PipelineRun run, PipelineDefinition definition, StageDefinition stage, DeclaredInputs? inputs, CancellationToken cancellationToken) =>
        WithInputsAsync(run, definition, stage, inputs, null, FactBag.Empty.With(new StageJobFact(job)), cancellationToken);

    /// <summary>
    /// A <c>requires</c> guard's verdict. While the stage waits on a missing input (which the driver plans before any other
    /// requirement), a guard that declares inputs isn't evaluated: its inputs may be the ones still missing, and a wait
    /// must not become a <c>SOURCE_ARTIFACT_MISSING</c> failure. One that declares none is evaluated as before.
    /// </summary>
    private async Task<GuardResult> RequiresGuardAsync(
        IGuard bound, PipelineRun run, PipelineDefinition definition, StageDefinition stage, GuardRequirement guard, bool waitingOnInput, CancellationToken cancellationToken)
    {
        if (guard.Inputs is not null && waitingOnInput)
        {
            return GuardResult.Pass;
        }

        var facts = await WithInputsAsync(run, definition, stage, guard.Inputs, null, FactBag.Empty, cancellationToken);
        return await bound.EvaluateAsync(new GuardContext(run.Id, run.ProjectId, stage.Id, run.ApprovalMode, facts), cancellationToken);
    }

    /// <summary>The output a veto or disagreement guard checks, as an <c>output</c> input reads it (<c>null</c> when the
    /// stage produced no text).</summary>
    private static StageOutputFact? OutputFact(PipelineDefinition definition, StageDefinition stage, string? output) =>
        output is null
            ? null
            : new StageOutputFact(stage.Output ?? string.Empty, definition.FindArtifact(stage.Output)?.Format ?? ArtifactFormat.Markdown, output);
}
