using System.Text.Json;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Rules;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>FR-344: a stage's veto (guards and veto agents) and what follows it; FR-509: a veto guard's declared inputs;
/// FR-513: veto rules.</summary>
public sealed partial class EngineRunDriver
{
    /// <summary>
    /// FR-344: every <c>veto</c> entry of <paramref name="stage"/>, in order: a guard's reasons when it isn't met, and a veto
    /// agent's findings (its own agent run, id derived from the job, so a redelivery reuses it). An unreadable veto agent
    /// output fails the stage (<c>VALIDATION</c>).
    /// </summary>
    private async Task<IReadOnlyList<string>> VetoFindingsAsync(
        JobExecution job, PipelineRun run, StageDefinition stage, PipelineDefinition definition, string? output, CancellationToken cancellationToken)
    {
        var findings = new List<string>();
        foreach (var veto in stage.Veto)
        {
            if (veto.Guard is not null || veto.Rule is not null)
            {
                // FR-513: a rule vetoes when it finds anything; its findings are attributed to its key, as a guard's to its name.
                var check = await RuleChecks.BindAsync(services, run, veto.Guard, veto.Rule, veto.Inputs, cancellationToken);
                var facts = await WithInputsAsync(run, definition, stage, check.Inputs, OutputFact(definition, stage, output), FactBag.Empty, cancellationToken);
                var result = await check.Guard.EvaluateAsync(new GuardContext(run.Id, run.ProjectId, stage.Id, run.ApprovalMode, facts), cancellationToken);
                if (!result.Ok)
                {
                    findings.AddRange(result.Reasons.Count == 0 ? [$"{check.Name} vetoed the stage."] : result.Reasons.Select(check.Attribute));
                }

                continue;
            }

            var agentKey = veto.Agent!;
            var vetoRun = await agents.RunAsync(
                new AgentStageRequest(run.Id, stage.Id, JobTriggers.StageEntered)
                {
                    AgentKey = agentKey,
                    AgentRunId = AgentRunRules.RunId(job.Id, VetoRunKey(agentKey)),
                    JobAttempt = job.Attempt,
                    JobId = job.Id,
                },
                cancellationToken);
            vetoRun.ThrowIfFailed();
            if (vetoRun.End != AgentStageEnd.Stored)
            {
                throw new JobFailedException($"The {agentKey} veto of {stage.Id} did not finish.", transient: false, EngineErrorCodes.Validation);
            }

            var said = RunDriverRules.ReadVetoFindings(OutputText(vetoRun.Last))
                ?? throw new JobFailedException(
                    $"The {agentKey} veto of {stage.Id} must answer {{ \"findings\": [...] }} or {{ \"approve\": true }}.",
                    transient: false,
                    EngineErrorCodes.Validation);
            findings.AddRange(said.Select(f => $"{agentKey}: {f}"));
        }

        return findings;
    }

    /// <summary>FR-344: the run key of a veto agent's run (FR-310).</summary>
    public static string VetoRunKey(string agentKey) => "veto-" + agentKey;

    /// <summary>FR-344: store the findings on the stage execution, then <c>on_veto</c>: back to its target, or end
    /// <c>completed</c> with outcome <c>vetoed</c> (one save).</summary>
    private async Task VetoAsync(
        PipelineRun run, StageExecution execution, PipelineDefinition definition, IReadOnlyList<string> findings, CancellationToken cancellationToken)
    {
        execution.VetoFindings = JsonSerializer.Serialize(findings);
        var next = RunDriverRules.OnVetoed(definition, State(run), run.Revisions);
        // §8: one line per veto (ids and counts; the stage execution's span carries tevrin.veto once it closes).
        var vetoes = string.Join(",", EngineTelemetry.VetoNames(findings));
        LogVetoed(logger, run.Id, run.CurrentStage, vetoes, findings.Count, next is VetoNext.EndVetoed ? "end" : "route");
        switch (next)
        {
            case VetoNext.Move move:
                await BackAsync(run, definition, move.Back, cancellationToken);
                break;

            case VetoNext.EndVetoed end:
                var now = time.GetUtcNow();
                run.PackStatus = end.PackStatus;
                run.Status = GenericRunStatus.Completed;
                run.Outcome = RunDriverRules.VetoedOutcome;
                run.CompletedAt = now;
                await StageExecutionWriter.EndAsync(db, run.Id, GenericRunStatus.Completed, now, cancellationToken);
                ScheduleFollowUps(run, definition, now);
                LogCompleted(logger, run.Id);
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
