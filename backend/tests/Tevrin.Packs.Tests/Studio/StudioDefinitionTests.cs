using System.Text.Json;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-398, FR-399, FR-400, FR-403, FR-404, FR-405: the studio pack registers <c>content-studio</c>, which loads
/// through the real loader and the §4.49 validator, with its schemas, prompts, guards and handler, and no tools or
/// external handlers. FR-518 (1.0.0): version 2 names the rules that replaced the converted guards
/// (<see cref="StudioRules"/>) where version 1 named them.</summary>
public class StudioDefinitionTests
{
    private static PipelineRegistry Registry() => new([new StudioPack()], [], Array.Empty<JobHandlerRegistration>());

    private static PipelineDefinition Definition() =>
        Registry().Definitions.Single(d => d.Definition?.Pipeline == StudioPack.PipelineId).Definition!;

    private static Dictionary<string, StageDefinition> Stages() => Definition().Stages.ToDictionary(s => s.Id);

    [Fact]
    public void FR400_content_studio_loads_and_passes_the_validator_engine_controlled()
    {
        var registry = Registry();
        var loaded = registry.Definitions.Single(d => d.Name == StudioPack.DefinitionName);

        Assert.Empty(registry.Errors.Select(e => e.Error.ToString()));
        Assert.Empty(loaded.Errors.Select(e => $"{e.Code} at {e.Path}: {e.Message}"));
        Assert.Equal(["scout", "research", "write", "edit", "package", "render", "review"], loaded.Definition!.Stages.Select(s => s.Id));
        Assert.True(registry.TryGet(StudioPack.PipelineId, out _));
        Assert.Equal(RunControl.Engine, registry.RunControlOf(StudioPack.PipelineId));
    }

    [Fact]
    public void FR400_concurrency_many_triggers_manual_and_webhook_with_the_brief_advisory_by_default_and_3_revisions()
    {
        var definition = Definition();

        Assert.Equal(RunConcurrency.Many, definition.Concurrency.Runs);
        Assert.Equal([TriggerKind.Manual, TriggerKind.Webhook], definition.DeclaredTriggers.Select(t => t.Kind));
        Assert.Equal(StudioArtifacts.ContentBrief, definition.TriggerOf(TriggerKind.Webhook)!.Input);
        Assert.Equal([ApprovalMode.Strict, ApprovalMode.Advisory], definition.ApprovalModes);
        Assert.Equal(ApprovalMode.Advisory, definition.DefaultApprovalMode);
        Assert.Equal(3, definition.Limits!.Revisions);
    }

    [Fact]
    public void FR399_artifacts_scopes_inputs_formats_schemas_and_approval()
    {
        var definition = Definition();

        var profile = definition.FindArtifact(StudioArtifacts.ChannelProfile)!;
        Assert.Equal((ArtifactScope.Project, ArtifactApproval.Required, ArtifactFormat.Json), (profile.Scope, profile.Approval, profile.Format));
        Assert.Equal("Channel profile", profile.Title);

        var brief = definition.FindArtifact(StudioArtifacts.ContentBrief)!;
        Assert.True(brief.Input);
        Assert.Equal((ArtifactApproval.AutoLock, ArtifactFormat.Json), (brief.Approval, brief.Format));

        foreach (var key in new[] { StudioArtifacts.Topic, StudioArtifacts.ResearchNotes, StudioArtifacts.Script, StudioArtifacts.EditReview, StudioArtifacts.Package })
        {
            var artifact = definition.FindArtifact(key)!;
            Assert.Equal((ArtifactScope.Run, ArtifactApproval.AutoLock, ArtifactFormat.Json, false), (artifact.Scope, artifact.Approval, artifact.Format, artifact.Input));
        }

        Assert.All(StudioArtifacts.Json, key => Assert.Equal(StudioArtifacts.SchemaOf(key), definition.FindArtifact(key)!.Schema));
        var pack = definition.FindArtifact(StudioArtifacts.ProductionPack)!;
        Assert.Equal((ArtifactFormat.Markdown, ArtifactApproval.Required), (pack.Format, pack.Approval));
    }

    [Fact]
    public void FR400_FR401_scout_reads_a_year_of_topics_requires_the_brief_and_vetoes_repeats()
    {
        var scout = Stages()["scout"];

        Assert.Equal((StudioAgents.TopicScout, StudioPrompts.TopicScout, StudioArtifacts.Topic), (scout.Agent!.Key, scout.Agent.Prompt, scout.Output));
        Assert.Equal([StudioArtifacts.ContentBrief, StudioArtifacts.ChannelProfile], scout.Inputs);
        var runs = Assert.Single(scout.FromRuns);
        Assert.Equal(
            (StudioPack.PipelineId, StudioArtifacts.Topic, "365d", GenericRunStatus.Completed),
            (runs.Pipeline, runs.Artifact, runs.Window, runs.Status));
        Assert.Equal<StageRequirement>(
            [new InputRequirement(StudioArtifacts.ContentBrief), new RuleRequirement(StudioRules.BriefLimits)], scout.Requires);
        Assert.Equal([new VetoDefinition(StudioGuardNames.RepeatTopic, null)], scout.Veto);
        Assert.Equal(OnVetoDefinition.EndVetoed, scout.OnVeto);
    }

    [Fact]
    public void FR400_FR401_research_is_grounded_with_retry_escalation_and_feedback()
    {
        var research = Stages()["research"];

        Assert.Equal((StudioAgents.Researcher, StudioArtifacts.ResearchNotes), (research.Agent!.Key, research.Output));
        Assert.Equal([StudioArtifacts.ContentBrief, StudioArtifacts.Topic], research.Inputs);
        Assert.Equal([new StageValidation(StudioGuardNames.ResearchGrounding)], research.Validate);
        Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), research.OnInvalid);
        Assert.Equal(new FeedbackInjectionDefinition(true, 10), research.Feedback);
    }

    [Fact]
    public void FR400_FR402_write_runs_the_traceability_guard_then_the_fact_checker_with_feedback()
    {
        var write = Stages()["write"];

        Assert.Equal((StudioAgents.ScriptWriter, StudioArtifacts.Script), (write.Agent!.Key, write.Output));
        Assert.Equal([StudioArtifacts.Topic, StudioArtifacts.ResearchNotes, StudioArtifacts.ChannelProfile], write.Inputs);
        Assert.Equal([StudioGuardNames.ScriptTraceability, null], write.Validate.Select(v => v.Guard));
        Assert.Equal([null, StudioAgents.ScriptFactChecker], write.Validate.Select(v => v.Agent));
        Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), write.OnInvalid);
        Assert.Equal(new FeedbackInjectionDefinition(true, 10), write.Feedback);
        var binding = Assert.Single(write.Agents);
        Assert.Equal(
            (StudioAgents.ScriptFactChecker, StudioJobTypes.ScriptFactCheck, StudioPrompts.ScriptFactChecker),
            (binding.Key, binding.JobType, binding.Prompt));
        Assert.Equal([StudioArtifacts.ResearchNotes, StudioArtifacts.ContentBrief], binding.Inputs);
    }

    [Fact]
    public void FR403_edit_routes_back_to_research_or_write()
    {
        var edit = Stages()["edit"];

        Assert.Equal((StudioAgents.Editor, StudioArtifacts.EditReview), (edit.Agent!.Key, edit.Output));
        Assert.Equal([StudioArtifacts.Topic, StudioArtifacts.ResearchNotes, StudioArtifacts.Script, StudioArtifacts.ChannelProfile], edit.Inputs);
        Assert.Equal(["research", "write"], edit.Routes);
        Assert.Equal(new RunLimits(3, InvalidOutcome.Escalate), Definition().Limits);
    }

    [Fact]
    public void FR404_package_makes_3_variants_picked_at_a_gate_each_checked_by_the_package_rules()
    {
        var package = Stages()["package"];

        Assert.Equal((StudioAgents.Packager, StudioArtifacts.Package), (package.Agent!.Key, package.Output));
        Assert.Equal([StudioArtifacts.Topic, StudioArtifacts.ResearchNotes, StudioArtifacts.Script, StudioArtifacts.ChannelProfile], package.Inputs);
        Assert.Equal(new VariantsDefinition(3, null), package.Variants);
        Assert.Equal([new StageValidation(StudioGuardNames.PackageRules)], package.Validate);
        Assert.Equal(new OnInvalidPolicy(true, 2, InvalidOutcome.Fail), package.OnInvalid);
    }

    [Fact]
    public void FR405_render_then_the_publish_approval_gate_rejecting_back_to_write()
    {
        var stages = Stages();
        var render = stages["render"];
        var review = stages["review"];

        Assert.Equal((StudioHandlerNames.Render, StudioArtifacts.ProductionPack), (render.Handler, render.Output));
        Assert.Equal(
            [StudioArtifacts.Topic, StudioArtifacts.Script, StudioArtifacts.ResearchNotes, StudioArtifacts.Package, StudioArtifacts.ContentBrief],
            render.Inputs);
        var gate = review.Gate!;
        Assert.Equal((StudioGates.PublishApproval, StudioArtifacts.ProductionPack), (gate.Type, gate.Approves));
        Assert.Equal([ApprovalMode.Strict, ApprovalMode.Advisory], gate.Modes);
        Assert.Equal(new RejectTransition("write", IterationCap.Fixed(3)), review.OnReject);
        Assert.Equal("Review the production pack", review.Title);
    }

    /// <summary>FR-405, §7 (M79b): the publish gate's copy comes from its <c>description</c>, not the stage title or the
    /// frontend: Tevrin publishes nothing, and the person publishes the video themselves.</summary>
    [Fact]
    public void FR405_the_publish_approval_gate_description_says_tevrin_publishes_nothing()
    {
        var description = Stages()["review"].Gate!.Description;

        Assert.NotNull(description);
        Assert.StartsWith("Tevrin publishes nothing.", description, StringComparison.Ordinal);
        Assert.Contains("publish the video yourself", description, StringComparison.Ordinal);
        Assert.InRange(description.Length, 1, StageGate.DescriptionMaxLength);
    }

    [Fact]
    public void FR400_declares_views_7d_and_ctr_pct_as_numbers_on_the_package_variants_stage()
    {
        var outcomes = Definition().Outcomes;

        Assert.Equal(["views_7d", "ctr_pct"], outcomes.Select(o => o.Metric));
        Assert.All(outcomes, o =>
        {
            Assert.Equal(OutcomeScoreKind.Number, o.Kind);
            Assert.Equal("package", o.TargetStage);
            Assert.Null(o.Prediction);
        });
    }

    [Fact]
    public void FR405_the_pack_registers_no_tools_and_no_external_handlers_and_no_stage_lists_tools()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);

        Assert.Empty(pack.Tools);
        Assert.Equal(StudioHandlerNames.All, pack.Handlers.Order(StringComparer.Ordinal));
        Assert.Empty(pack.ExternalHandlers);
        Assert.Empty(pack.ExternalTools);
        Assert.All(StudioHandlerNames.All, h => Assert.False(registry.IsExternal(PipelineComponentKind.StageHandler, h), h));
        foreach (var stage in Definition().Stages)
        {
            Assert.Empty(stage.Agent?.Tools ?? []);
            Assert.All(stage.Agents, binding => Assert.Empty(binding.Tools));
        }

        Assert.DoesNotContain("tools:", StudioPack.ReadText("Definitions/" + StudioPack.DefinitionName), StringComparison.Ordinal);
    }

    [Fact]
    public void FR398_the_pack_registers_its_schemas_prompts_guards_handler_and_job_type()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);

        Assert.Equal(StudioPack.PackId, pack.PackId);
        Assert.Equal(StudioArtifacts.Json.Select(StudioArtifacts.SchemaOf).Order(StringComparer.Ordinal), pack.Schemas.Keys.Order(StringComparer.Ordinal));
        Assert.All(pack.Schemas.Values, json => JsonDocument.Parse(json).Dispose());
        Assert.Equal(StudioPrompts.All.Order(StringComparer.Ordinal), pack.Prompts.Keys.Order(StringComparer.Ordinal));
        Assert.All(StudioGuardNames.All, g => Assert.True(registry.Registers(PipelineComponentKind.Guard, g), g));
        Assert.All(StudioHandlerNames.All, h => Assert.True(registry.Registers(PipelineComponentKind.StageHandler, h), h));
        Assert.All(StudioGuardNames.All.Concat(StudioHandlerNames.All), n => Assert.StartsWith(StudioPack.PackId + ".", n, StringComparison.Ordinal));

        // FR-518 (1.0.0): the converted items are rules of the pack, which load with their examples passing.
        Assert.Equal(StudioRules.All.Select(r => r + ".rule.yaml"), pack.Rules.Select(r => r.Name));
        Assert.Equal(StudioRules.All.Order(StringComparer.Ordinal), registry.RulesOf(StudioPack.PackId).Rules.Keys.Order(StringComparer.Ordinal));
        Assert.True(registry.IsValid, string.Join(" | ", registry.Errors.Select(e => e.Error.ToString())));
    }

    [Fact]
    public void FR398_each_agent_prompt_serves_its_stage()
    {
        var pack = Assert.Single(Registry().Packs);

        Assert.All(Definition().Stages.Where(s => s.Agent is not null), stage =>
            Assert.Null(AgentPromptPlaceholders.Problem(stage, pack.Prompts[stage.Agent!.Prompt!], [])));
    }

    [Fact]
    public void FR398_the_keys_match_the_definition()
    {
        var definition = Definition();
        var agents = definition.Stages
            .SelectMany(s => s.Agents.Select(b => b.Key).Prepend(s.Agent?.Key))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal);

        Assert.Equal(StudioAgents.All.Order(StringComparer.Ordinal), agents.Order(StringComparer.Ordinal));
        Assert.Equal(
            StudioArtifacts.Json.Concat(StudioArtifacts.Markdown).Order(StringComparer.Ordinal),
            definition.Artifacts.Select(a => a.Key).Order(StringComparer.Ordinal));
        Assert.Contains(EngineGates.VariantSelect, StudioGates.All);
    }
}
