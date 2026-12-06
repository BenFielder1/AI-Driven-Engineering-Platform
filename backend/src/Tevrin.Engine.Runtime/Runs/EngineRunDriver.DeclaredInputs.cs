using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Rules;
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

    /// <summary>A handler's base facts: the job it runs in (<see cref="StageJobFact"/>) and its declared inputs: for a
    /// <c>compute:</c> or <c>fetch:</c> reference (FR-515, FR-516) the inputs its rule declares, else the handler's own.</summary>
    private async Task<FactBag> JobFactsAsync(
        JobExecution job, PipelineRun run, PipelineDefinition definition, StageDefinition stage, string? handler, DeclaredInputs? inputs, CancellationToken cancellationToken)
    {
        if (handler is not null && RuleHandlers.IsRule(handler))
        {
            var packId = (await definitions.ResolveAsync(run, cancellationToken))?.PackId;
            inputs = services.GetService(typeof(RuleStageHandlers)) is RuleStageHandlers rules ? rules.Inputs(packId, handler, null) : null;
        }

        return await WithInputsAsync(run, definition, stage, inputs, null, FactBag.Empty.With(new StageJobFact(job)), cancellationToken);
    }

    /// <summary>
    /// The verdicts of the stage's <c>requires</c> guards (by name) and FR-513 rules (by <see cref="RuleReferences.FactKey"/>),
    /// for <see cref="PipelineStateMachine.UnmetRequirements"/>.
    /// </summary>
    private async Task<Dictionary<string, GuardResult>> RequiresChecksAsync(
        PipelineRun run, PipelineDefinition definition, StageDefinition stage, bool waitingOnInput, CancellationToken cancellationToken)
    {
        var verdicts = new Dictionary<string, GuardResult>(StringComparer.Ordinal);
        foreach (var requirement in stage.Requires)
        {
            var (key, check) = requirement switch
            {
                GuardRequirement guard => (guard.Guard, await RuleChecks.BindAsync(services, run, guard.Guard, null, guard.Inputs, cancellationToken)),
                RuleRequirement rule => (RuleReferences.FactKey(rule.Rule), await RuleChecks.BindAsync(services, run, null, rule.Rule, null, cancellationToken)),
                _ => (null, null),
            };
            if (key is not null)
            {
                verdicts[key] = await RequiresGuardAsync(check!, run, definition, stage, waitingOnInput, cancellationToken);
            }
        }

        return verdicts;
    }

    /// <summary>
    /// A <c>requires</c> guard's (or rule's) verdict. While the stage waits on a missing input (which the driver plans before
    /// any other requirement), a check that declares inputs isn't evaluated: its inputs may be the ones still missing, and a
    /// wait must not become a <c>SOURCE_ARTIFACT_MISSING</c> failure. One that declares none is evaluated as before.
    /// </summary>
    private async Task<GuardResult> RequiresGuardAsync(
        BoundCheck check, PipelineRun run, PipelineDefinition definition, StageDefinition stage, bool waitingOnInput, CancellationToken cancellationToken)
    {
        if (check.Inputs is not null && waitingOnInput)
        {
            return GuardResult.Pass;
        }

        var facts = await WithInputsAsync(run, definition, stage, check.Inputs, null, FactBag.Empty, cancellationToken);
        return await check.Guard.EvaluateAsync(new GuardContext(run.Id, run.ProjectId, stage.Id, run.ApprovalMode, facts), cancellationToken);
    }

    /// <summary>The output a veto or disagreement guard checks, as an <c>output</c> input reads it (<c>null</c> when the
    /// stage produced no text).</summary>
    private static StageOutputFact? OutputFact(PipelineDefinition definition, StageDefinition stage, string? output) =>
        output is null
            ? null
            : new StageOutputFact(stage.Output ?? string.Empty, definition.FindArtifact(stage.Output)?.Format ?? ArtifactFormat.Markdown, output);
}
