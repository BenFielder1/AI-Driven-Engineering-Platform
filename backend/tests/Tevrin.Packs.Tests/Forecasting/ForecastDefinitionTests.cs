using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-407, FR-409, FR-410, FR-416: the forecasting pack registers <c>forecast</c> and
/// <c>forecast-calibration</c>, which load through the real loader and the §4.49 validator, with their schemas, prompts,
/// guards and handlers, and no tools, gates or external handlers. FR-518 (1.0.0): <c>forecast</c> version 2 names the rules
/// that replaced the converted guards and handler (<see cref="ForecastingRules"/>) where version 1 named them.</summary>
public class ForecastDefinitionTests
{
    private static PipelineRegistry Registry() => new([new ForecastingPack()], [], Array.Empty<JobHandlerRegistration>());

    private static PipelineDefinition Definition(string pipeline = ForecastingPack.ForecastPipelineId) =>
        Registry().Definitions.Single(d => d.Definition?.Pipeline == pipeline).Definition!;

    private static Dictionary<string, StageDefinition> Stages(string pipeline = ForecastingPack.ForecastPipelineId) =>
        Definition(pipeline).Stages.ToDictionary(s => s.Id);

    [Fact]
    public void FR410_FR416_both_pipelines_load_and_pass_the_validator_engine_controlled()
    {
        var registry = Registry();

        Assert.Empty(registry.Errors.Select(e => e.Error.ToString()));
        Assert.All(registry.Definitions, d => Assert.Empty(d.Errors.Select(e => $"{d.Name}: {e.Code} at {e.Path}: {e.Message}")));
        Assert.Equal(
            ["snapshot", "price", "news", "forecast", "combine", "brief", "resolve"],
            Definition().Stages.Select(s => s.Id));
        Assert.Equal(["stats", "write"], Definition(ForecastingPack.CalibrationPipelineId).Stages.Select(s => s.Id));
        foreach (var pipeline in new[] { ForecastingPack.ForecastPipelineId, ForecastingPack.CalibrationPipelineId })
        {
            Assert.True(registry.TryGet(pipeline, out _), pipeline);
            Assert.Equal(RunControl.Engine, registry.RunControlOf(pipeline));
        }
    }

    [Fact]
    public void FR410_concurrency_many_triggers_manual_and_webhook_autonomous_by_default_and_no_gates()
    {
        var definition = Definition();

        Assert.Equal(RunConcurrency.Many, definition.Concurrency.Runs);
        Assert.Equal([TriggerKind.Manual, TriggerKind.Webhook], definition.DeclaredTriggers.Select(t => t.Kind));
        Assert.Equal(ForecastingArtifacts.ForecastRequest, definition.TriggerOf(TriggerKind.Webhook)!.Input);
        Assert.Equal([ApprovalMode.Advisory, ApprovalMode.Autonomous], definition.ApprovalModes);
        Assert.Equal(ApprovalMode.Autonomous, definition.DefaultApprovalMode);
        Assert.All(definition.Stages, s => Assert.Null(s.Gate));
    }

    [Fact]
    public void FR409_artifacts_are_run_scoped_auto_locked_with_schemas_and_no_project_scope()
    {
        var definition = Definition();

        Assert.True(definition.FindArtifact(ForecastingArtifacts.ForecastRequest)!.Input);
        Assert.All(definition.Artifacts, a => Assert.Equal((ArtifactScope.Run, ArtifactApproval.AutoLock), (a.Scope, a.Approval)));
        Assert.Equal(ArtifactFormat.Markdown, definition.FindArtifact(ForecastingArtifacts.ForecastBrief)!.Format);
        foreach (var key in definition.Artifacts.Select(a => a.Key).Where(k => k != ForecastingArtifacts.ForecastBrief))
        {
            Assert.Equal((ArtifactFormat.Json, ForecastingArtifacts.SchemaOf(key)), (definition.FindArtifact(key)!.Format, definition.FindArtifact(key)!.Schema));
        }
    }

    [Fact]
    public void FR410_FR411_snapshot_requires_the_request_and_vetoes_a_closed_or_non_binary_market_then_price_is_its_own_stage()
    {
        var stages = Stages();
        var snapshot = stages["snapshot"];
        var price = stages["price"];

        // FR-621 (1.1.0): both are computations over a Polymarket data source.
        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Compute, ForecastingRules.MarketSnapshot), ForecastingArtifacts.Market), (snapshot.Handler, snapshot.Output));
        Assert.Equal([ForecastingArtifacts.ForecastRequest], snapshot.Inputs);
        Assert.Equal<StageRequirement>([new InputRequirement(ForecastingArtifacts.ForecastRequest)], snapshot.Requires);
        Assert.Equal([new VetoDefinition(null, null) { Rule = ForecastingRules.MarketOpen }], snapshot.Veto);
        Assert.Equal(OnVetoDefinition.EndVetoed, snapshot.OnVeto);
        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Compute, ForecastingRules.MarketPrice), ForecastingArtifacts.MarketPrice), (price.Handler, price.Output));
    }

    [Fact]
    public void FR410_FR412_news_is_grounded_with_retry_and_escalation()
    {
        var news = Stages()["news"];

        Assert.Equal((ForecastingAgents.NewsAnalyst, ForecastingPrompts.NewsAnalyst, ForecastingArtifacts.NewsBrief), (news.Agent!.Key, news.Agent.Prompt, news.Output));
        Assert.Equal([ForecastingArtifacts.Market, ForecastingArtifacts.ForecastRequest], news.Inputs);
        Assert.Equal([new StageValidation(null) { Rule = ForecastingRules.NewsGrounding }], news.Validate);
        Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), news.OnInvalid);
    }

    [Fact]
    public void FR410_FR413_forecast_fans_out_to_three_bound_forecasters_that_never_get_the_market_price()
    {
        var forecast = Stages()["forecast"];

        Assert.Equal([ForecastingArtifacts.Market, ForecastingArtifacts.NewsBrief], forecast.Inputs);
        Assert.DoesNotContain(ForecastingArtifacts.MarketPrice, forecast.Inputs);
        Assert.Equal(ForecastingAgents.Forecasters, forecast.FanOut!.Agents);
        Assert.Equal(ForecastingAgents.Forecasters, forecast.Agents.Select(b => b.Key));
        Assert.Equal([ForecastingJobTypes.BaseRate, ForecastingJobTypes.News, ForecastingJobTypes.Skeptic], forecast.Agents.Select(b => b.JobType));
        Assert.Equal([ForecastingPrompts.BaseRate, ForecastingPrompts.News, ForecastingPrompts.Skeptic], forecast.Agents.Select(b => b.Prompt));
        Assert.All(forecast.Agents, b => Assert.DoesNotContain(ForecastingArtifacts.MarketPrice, b.Inputs));
        Assert.Equal(new OnInvalidPolicy(true, 2, InvalidOutcome.Fail), forecast.OnInvalid);
        Assert.Equal(ForecastingArtifacts.Forecast, forecast.Output);
    }

    [Fact]
    public void FR410_FR414_combine_aggregates_the_forecasts_with_the_spread_guard_and_brief_reads_everything()
    {
        var stages = Stages();
        var combine = stages["combine"];
        var brief = stages["brief"];

        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Compute, ForecastingRules.Combine), ForecastingArtifacts.Consensus), (combine.Handler, combine.Output));
        Assert.Equal([ForecastingArtifacts.MarketPrice], combine.Inputs);
        Assert.Equal(new AggregateDefinition("forecast", null) { DisagreementRule = ForecastingRules.Spread }, combine.Aggregate);
        Assert.Equal((ForecastingAgents.DeskWriter, ForecastingArtifacts.ForecastBrief), (brief.Agent!.Key, brief.Output));
        Assert.Equal(
            [ForecastingArtifacts.Market, ForecastingArtifacts.MarketPrice, ForecastingArtifacts.NewsBrief, ForecastingArtifacts.Consensus],
            brief.Inputs);
    }

    [Fact]
    public void FR410_FR415_resolve_is_a_daily_handler_follow_up_for_400_days()
    {
        var definition = Definition();
        var followUp = Assert.Single(definition.FollowUps);

        Assert.Equal("resolve", followUp.Stage);
        Assert.Equal((TimeSpan.FromDays(1), TimeSpan.FromDays(400)), FollowUpRules.Repeat(followUp) is { } r ? (r.Every, r.For) : default);
        Assert.True(FollowUpRules.IsFollowUpStage(definition, "resolve"));
        Assert.Equal(ForecastingHandlerNames.Resolve, Stages()["resolve"].Handler);
    }

    [Fact]
    public void FR410_declares_forecasters_desk_and_market_as_brier_scores_on_forecast_combine_and_price()
    {
        var outcomes = Definition().Outcomes;

        Assert.Equal(ForecastingMetrics.All, outcomes.Select(o => o.Metric));
        Assert.All(outcomes, o => Assert.Equal(OutcomeScoreKind.ProbabilityBrier, o.Kind));
        Assert.Equal(
            [("forecast", "forecast", "probability"), ("combine", "consensus", "probability"), ("price", "market_price", "yesPrice")],
            outcomes.Select(o => (o.TargetStage, o.Prediction!.Artifact, o.Prediction.Path)));
    }

    [Fact]
    public void FR416_calibration_reads_400_days_of_completed_consensus_with_outcomes_manual_or_scheduled_with_no_gates()
    {
        var definition = Definition(ForecastingPack.CalibrationPipelineId);
        var stages = Stages(ForecastingPack.CalibrationPipelineId);

        Assert.Equal([TriggerKind.Manual, TriggerKind.Schedule], definition.DeclaredTriggers.Select(t => t.Kind));
        // FR-621 (1.1.0): the computation declares the from_runs input itself.
        Assert.Empty(stages["stats"].FromRuns);
        var runs = Assert.Single(ForecastingRuleHarness.Rule(ForecastingRules.CalibrationStats).Inputs!.Entries).FromRuns!;
        Assert.Equal(
            (ForecastingPack.ForecastPipelineId, ForecastingArtifacts.Consensus, "400d", GenericRunStatus.Completed, true),
            (runs.Pipeline, runs.Artifact, runs.Window, runs.Status, runs.WithOutcomes));
        Assert.Equal(
            (RuleHandlers.Name(UserPackRuleType.Compute, ForecastingRules.CalibrationStats), ForecastingArtifacts.CalibrationStats),
            (stages["stats"].Handler, stages["stats"].Output));
        Assert.Equal((ForecastingAgents.CalibrationWriter, ForecastingArtifacts.CalibrationReport), (stages["write"].Agent!.Key, stages["write"].Output));
        Assert.Equal(ArtifactFormat.Markdown, definition.FindArtifact(ForecastingArtifacts.CalibrationReport)!.Format);
        Assert.All(definition.Stages, s => Assert.Null(s.Gate));
    }
}
