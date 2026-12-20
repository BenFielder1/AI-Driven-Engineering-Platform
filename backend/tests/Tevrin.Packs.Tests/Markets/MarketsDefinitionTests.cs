using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>FR-418, FR-420, FR-421: the markets pack registers <c>market-research</c>, which loads through the real loader
/// and the §4.49 validator, with its schemas, prompts, guards and handlers. FR-518 (1.0.0): version 2 names the rules that
/// replaced the converted guard and handler (<see cref="MarketsRules"/>) where version 1 named them.</summary>
public class MarketsDefinitionTests
{
    private static readonly string[] Grounded = ["scan", "bull", "bear", "bull_rebut", "bear_rebut"];

    private static PipelineRegistry Registry() => new([new MarketsPack()], [], Array.Empty<JobHandlerRegistration>());

    private static PipelineDefinition Definition() => Registry().Definitions.Single().Definition!;

    private static Dictionary<string, StageDefinition> Stages() => Definition().AllStages.ToDictionary(s => s.Id);

    [Fact]
    public void FR421_the_pipeline_loads_and_passes_the_validator_engine_controlled()
    {
        var registry = Registry();

        Assert.Empty(registry.Errors.Select(e => e.Error.ToString()));
        Assert.All(registry.Definitions, d => Assert.Empty(d.Errors.Select(e => $"{d.Name}: {e.Code} at {e.Path}: {e.Message}")));
        Assert.Equal(
            ["snapshot", "scan", "cases", "rebuttals", "propose", "review", "record", "grade", "postmortem"],
            Definition().Stages.Select(s => s.Id));
        Assert.True(registry.TryGet(MarketsPack.PipelineId, out _));
        Assert.Equal(RunControl.Engine, registry.RunControlOf(MarketsPack.PipelineId));
    }

    [Fact]
    public void FR421_concurrency_many_triggers_manual_and_webhook_three_modes_advisory_by_default()
    {
        var definition = Definition();

        Assert.Equal(RunConcurrency.Many, definition.Concurrency.Runs);
        Assert.Equal([TriggerKind.Manual, TriggerKind.Webhook], definition.DeclaredTriggers.Select(t => t.Kind));
        Assert.Equal(MarketsArtifacts.ResearchRequest, definition.TriggerOf(TriggerKind.Webhook)!.Input);
        Assert.Equal([ApprovalMode.Strict, ApprovalMode.Advisory, ApprovalMode.Autonomous], definition.ApprovalModes);
        Assert.Equal(ApprovalMode.Advisory, definition.DefaultApprovalMode);
    }

    [Fact]
    public void FR420_project_artifacts_need_approval_and_every_other_artifact_is_auto_locked_json()
    {
        var definition = Definition();

        Assert.Equal(MarketsArtifacts.Json.Order(StringComparer.Ordinal), definition.Artifacts.Select(a => a.Key).Order(StringComparer.Ordinal));
        Assert.True(definition.FindArtifact(MarketsArtifacts.ResearchRequest)!.Input);
        foreach (var artifact in definition.Artifacts)
        {
            var project = artifact.Key is MarketsArtifacts.DeskProfile or MarketsArtifacts.Portfolio;
            Assert.Equal(
                (project ? ArtifactScope.Project : ArtifactScope.Run, project ? ArtifactApproval.Required : ArtifactApproval.AutoLock, ArtifactFormat.Json, MarketsArtifacts.SchemaOf(artifact.Key)),
                (artifact.Scope, artifact.Approval, artifact.Format, artifact.Schema));
        }
    }

    [Fact]
    public void FR421_FR422_snapshot_requires_the_request_and_vetoes_with_the_universe_guard()
    {
        var snapshot = Stages()["snapshot"];

        Assert.Equal((MarketsHandlerNames.PriceSnapshot, MarketsArtifacts.PriceSnapshot), (snapshot.Handler, snapshot.Output));
        Assert.Equal<StageRequirement>([new InputRequirement(MarketsArtifacts.ResearchRequest)], snapshot.Requires);
        Assert.Equal([new VetoDefinition(null, null) { Rule = MarketsRules.Universe }], snapshot.Veto);
        Assert.Equal(OnVetoDefinition.EndVetoed, snapshot.OnVeto);
    }

    [Fact]
    public void FR421_bull_and_bear_run_in_parallel_without_each_others_case_and_both_rebuttals_read_both()
    {
        var stages = Stages();
        var cases = Definition().FindStage("cases")!.Parallel!;
        var rebuttals = Definition().FindStage("rebuttals")!.Parallel!;

        Assert.Equal([["bull"], ["bear"]], cases.Branches.Select(b => b.Select(s => s.Id)));
        Assert.Equal([["bull_rebut"], ["bear_rebut"]], rebuttals.Branches.Select(b => b.Select(s => s.Id)));
        Assert.Equal((BranchFailurePolicy.Fail, BranchFailurePolicy.Fail), (cases.OnBranchFailure, rebuttals.OnBranchFailure));
        foreach (var id in new[] { "bull", "bear" })
        {
            Assert.Equal([MarketsArtifacts.Scan, MarketsArtifacts.PriceSnapshot, MarketsArtifacts.ResearchRequest], stages[id].Inputs);
            Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Fail), stages[id].OnInvalid);
            Assert.Equal(10, stages[id].Feedback!.Limit);
        }

        foreach (var id in new[] { "bull_rebut", "bear_rebut" })
        {
            Assert.Contains(MarketsArtifacts.BullCase, stages[id].Inputs);
            Assert.Contains(MarketsArtifacts.BearCase, stages[id].Inputs);
            Assert.Equal(MarketsPrompts.Rebuttal, stages[id].Agent!.Prompt);
        }

        Assert.All(Grounded, id => Assert.Equal([new StageValidation(MarketsGuardNames.CaseGrounding)], stages[id].Validate));
        Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), stages["scan"].OnInvalid);
    }

    [Fact]
    public void FR424_propose_validates_the_risk_limits_and_the_risk_manager_can_veto_seeing_all_four_and_the_limits()
    {
        var propose = Stages()["propose"];
        var risk = Assert.Single(propose.Agents);

        Assert.Equal([new StageValidation(null) { Rule = MarketsRules.RiskLimits }], propose.Validate);
        Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), propose.OnInvalid);
        Assert.Equal([new VetoDefinition(null, MarketsAgents.RiskManager)], propose.Veto);
        Assert.Equal(OnVetoDefinition.EndVetoed, propose.OnVeto);
        Assert.Equal((MarketsAgents.RiskManager, MarketsJobTypes.RiskReview, MarketsPrompts.RiskManager, (string?)null), (risk.Key, risk.JobType, risk.Prompt, risk.Output));
        Assert.All(
            [MarketsArtifacts.Proposal, MarketsArtifacts.BullCase, MarketsArtifacts.BearCase, MarketsArtifacts.BullRebuttal, MarketsArtifacts.BearRebuttal,
                MarketsArtifacts.DeskProfile, MarketsArtifacts.Portfolio],
            key => Assert.Contains(key, risk.Inputs));
        Assert.Equal(10, propose.Feedback!.Limit);
    }

    [Fact]
    public void FR421_review_is_a_strict_only_decision_review_gate_saying_nothing_is_traded_then_record()
    {
        var stages = Stages();
        var gate = stages["review"].Gate!;

        Assert.Equal((MarketsGates.DecisionReview, MarketsArtifacts.Proposal), (gate.Type, gate.Approves));
        Assert.Equal([ApprovalMode.Strict], gate.Modes);
        Assert.StartsWith("Paper decision: nothing is traded.", gate.Description, StringComparison.Ordinal);
        Assert.Contains("not financial advice", gate.Description, StringComparison.Ordinal);
        Assert.Equal(new RejectTransition("propose", IterationCap.Fixed(3)), stages["review"].OnReject);
        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Compute, MarketsRules.Record), MarketsArtifacts.DecisionRecord), (stages["record"].Handler, stages["record"].Output));
    }

    [Fact]
    public void FR426_FR427_grade_repeats_daily_for_45_days_and_the_postmortem_at_32_days_writes_three_agents_feedback()
    {
        var definition = Definition();
        var postmortem = Stages()["postmortem"];

        Assert.Equal(["grade", "postmortem"], definition.FollowUps.Select(f => f.Stage));
        Assert.Equal((TimeSpan.FromDays(1), TimeSpan.FromDays(45)), FollowUpRules.Repeat(definition.FollowUps[0]) is { } r ? (r.Every, r.For) : default);
        Assert.Equal(MarketsHandlerNames.Grade, Stages()["grade"].Handler);
        Assert.Equal((MarketsAgents.PostMortem, MarketsArtifacts.Postmortem), (postmortem.Agent!.Key, postmortem.Output));
        Assert.Equal(
            [(MarketsAgents.BullAnalyst, "lessons.bull"), (MarketsAgents.BearAnalyst, "lessons.bear"), (MarketsAgents.PortfolioManager, "lessons.pm")],
            postmortem.WritesFeedback.Select(w => (w.Agent, w.From)));
    }

    [Fact]
    public void FR421_declares_three_returns_on_record_and_direction_20d_as_a_brier_score_on_propose()
    {
        var outcomes = Definition().Outcomes;

        Assert.Equal(MarketsMetrics.All, outcomes.Select(o => o.Metric));
        Assert.Equal(
            [(OutcomeScoreKind.Number, "record"), (OutcomeScoreKind.Number, "record"), (OutcomeScoreKind.Number, "record"), (OutcomeScoreKind.ProbabilityBrier, "propose")],
            outcomes.Select(o => (o.Kind, o.TargetStage)));
        Assert.Equal((MarketsArtifacts.Proposal, "upProbability"), (outcomes[3].Prediction!.Artifact, outcomes[3].Prediction!.Path));
    }
}
