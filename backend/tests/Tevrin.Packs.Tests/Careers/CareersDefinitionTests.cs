using System.Text.Json;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Triggers;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-378, FR-379, FR-380, FR-388, FR-390: the careers pack registers <c>job-application</c> and <c>job-digest</c>,
/// which load through the real loader and the §4.49 validator, with their schemas, prompts, guards and handlers, and no
/// tools or external handlers. FR-518 (1.0.0): <c>job-application</c> version 2 names the rules that replaced the
/// converted guards and handlers (<see cref="CareersRules"/>) where version 1 named them.</summary>
public class CareersDefinitionTests
{
    private static PipelineRegistry Registry() => new([new CareersPack()], [], Array.Empty<JobHandlerRegistration>());

    /// <summary>The loaded model of <paramref name="pipelineId"/>.</summary>
    private static PipelineDefinition Definition(string pipelineId) =>
        Registry().Definitions.Single(d => d.Definition?.Pipeline == pipelineId).Definition!;

    private static Dictionary<string, StageDefinition> Stages(string pipelineId) => Definition(pipelineId).Stages.ToDictionary(s => s.Id);

    /// <summary>D-0.9.0-13: with the CV's and the letter's fact-checkers as two agent keys (and job types) sharing one
    /// prompt, the definition passes the §4.49 validator and registers.</summary>
    [Fact]
    public void FR380_job_application_loads_and_passes_the_validator_engine_controlled()
    {
        var registry = Registry();
        var loaded = registry.Definitions.Single(d => d.Name == CareersPack.ApplicationDefinitionName);

        Assert.Empty(loaded.Errors.Select(e => $"{e.Code} at {e.Path}"));
        Assert.Equal(["scout", "assess", "score", "tailor", "letter", "render", "review", "track"], loaded.Definition!.Stages.Select(s => s.Id));
        Assert.True(registry.TryGet(CareersPack.ApplicationPipelineId, out _));
        Assert.Equal(RunControl.Engine, registry.RunControlOf(CareersPack.ApplicationPipelineId));
    }

    [Fact]
    public void FR390_job_digest_loads_and_passes_the_validator_engine_controlled()
    {
        var registry = Registry();

        Assert.Empty(registry.Definitions.Single(d => d.Name == CareersPack.DigestDefinitionName).Errors.Select(e => e.ToString()));
        Assert.True(registry.TryGet(CareersPack.DigestPipelineId, out var digest));
        Assert.Equal(RunControl.Engine, registry.RunControlOf(CareersPack.DigestPipelineId));
        Assert.Equal(["stats", "write"], digest.Definition!.Stages.Select(s => s.Id));
    }

    [Fact]
    public void FR380_concurrency_many_triggers_manual_and_webhook_with_the_posting_and_advisory_by_default()
    {
        var definition = Definition(CareersPack.ApplicationPipelineId);

        Assert.Equal(RunConcurrency.Many, definition.Concurrency.Runs);
        Assert.Equal([TriggerKind.Manual, TriggerKind.Webhook], definition.DeclaredTriggers.Select(t => t.Kind));
        Assert.Equal(CareersArtifacts.JobPosting, definition.TriggerOf(TriggerKind.Webhook)!.Input);
        Assert.Equal([ApprovalMode.Strict, ApprovalMode.Advisory], definition.ApprovalModes);
        Assert.Equal(ApprovalMode.Advisory, definition.DefaultApprovalMode);
    }

    [Fact]
    public void FR379_artifacts_scopes_inputs_formats_schemas_and_approval()
    {
        var definition = Definition(CareersPack.ApplicationPipelineId);

        foreach (var key in CareersArtifacts.ProjectScope)
        {
            var artifact = definition.FindArtifact(key)!;
            Assert.Equal((ArtifactScope.Project, ArtifactApproval.Required, ArtifactFormat.Json), (artifact.Scope, artifact.Approval, artifact.Format));
        }

        foreach (var key in new[] { CareersArtifacts.JobPosting, CareersArtifacts.Submission })
        {
            var artifact = definition.FindArtifact(key)!;
            Assert.True(artifact.Input, key);
            Assert.Equal((ArtifactApproval.AutoLock, ArtifactFormat.Json), (artifact.Approval, artifact.Format));
        }

        foreach (var key in new[]
        {
            CareersArtifacts.Job, CareersArtifacts.FitAssessment, CareersArtifacts.Fit, CareersArtifacts.TailoredCv, CareersArtifacts.CoverLetter,
            CareersArtifacts.ApplicationRecord,
        })
        {
            var artifact = definition.FindArtifact(key)!;
            Assert.Equal((ArtifactScope.Run, ArtifactApproval.AutoLock, ArtifactFormat.Json), (artifact.Scope, artifact.Approval, artifact.Format));
        }

        Assert.All(CareersArtifacts.Json.Where(k => k != CareersArtifacts.DigestStats), key =>
            Assert.Equal(CareersArtifacts.SchemaOf(key), definition.FindArtifact(key)!.Schema));
        var pack = definition.FindArtifact(CareersArtifacts.ApplicationPack)!;
        Assert.Equal((ArtifactFormat.Markdown, ArtifactApproval.Required), (pack.Format, pack.Approval));
        Assert.Equal("Mark sent", definition.FindArtifact(CareersArtifacts.Submission)!.Title);
    }

    [Fact]
    public void FR379_candidate_contact_is_never_an_agent_input()
    {
        foreach (var pipeline in new[] { CareersPack.ApplicationPipelineId, CareersPack.DigestPipelineId })
        {
            foreach (var stage in Definition(pipeline).Stages)
            {
                if (stage.Agent is not null)
                {
                    Assert.DoesNotContain(CareersArtifacts.CandidateContact, stage.Inputs);
                }

                Assert.All(stage.Agents, binding => Assert.DoesNotContain(CareersArtifacts.CandidateContact, binding.Inputs));
            }
        }

        Assert.Contains(CareersArtifacts.CandidateContact, Stages(CareersPack.ApplicationPipelineId)["render"].Inputs);
    }

    [Fact]
    public void FR380_scout_requires_the_posting_and_a_valid_master_cv_and_vetoes_duplicates()
    {
        var scout = Stages(CareersPack.ApplicationPipelineId)["scout"];

        Assert.Equal((CareersAgents.JobScout, CareersPrompts.JobScout, CareersArtifacts.Job), (scout.Agent!.Key, scout.Agent.Prompt, scout.Output));
        Assert.Equal([CareersArtifacts.JobPosting, CareersArtifacts.SearchProfile], scout.Inputs);
        Assert.Equal<StageRequirement>(
            [new InputRequirement(CareersArtifacts.JobPosting), new RuleRequirement(CareersRules.MasterCvValid)], scout.Requires);
        Assert.Equal([new VetoDefinition(null, null) { Rule = CareersRules.DuplicatePosting }], scout.Veto);
        Assert.Equal(OnVetoDefinition.EndVetoed, scout.OnVeto);
    }

    [Fact]
    public void FR380_assess_and_score_fit_evidence_retry_then_the_deterministic_score_and_threshold_veto()
    {
        var stages = Stages(CareersPack.ApplicationPipelineId);
        var assess = stages["assess"];
        var score = stages["score"];

        Assert.Equal((CareersAgents.FitScorer, CareersArtifacts.FitAssessment), (assess.Agent!.Key, assess.Output));
        Assert.Equal([CareersArtifacts.Job, CareersArtifacts.MasterCv, CareersArtifacts.SearchProfile], assess.Inputs);
        Assert.Equal([new StageValidation(null) { Rule = CareersRules.FitEvidence }], assess.Validate);
        Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), assess.OnInvalid);

        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Compute, CareersRules.FitScore), CareersArtifacts.Fit), (score.Handler, score.Output));
        Assert.Equal([CareersArtifacts.Job, CareersArtifacts.FitAssessment, CareersArtifacts.SearchProfile], score.Inputs);
        Assert.Equal([new VetoDefinition(null, null) { Rule = CareersRules.FitThreshold }], score.Veto);
        Assert.Equal(OnVetoDefinition.EndVetoed, score.OnVeto);
    }

    [Fact]
    public void FR380_FR385_tailor_and_letter_run_the_traceability_guard_then_the_fact_checker_with_feedback()
    {
        var stages = Stages(CareersPack.ApplicationPipelineId);
        var tailor = stages["tailor"];
        var letter = stages["letter"];

        Assert.Equal((CareersAgents.CvTailor, CareersArtifacts.TailoredCv), (tailor.Agent!.Key, tailor.Output));
        Assert.Equal([CareersArtifacts.MasterCv, CareersArtifacts.Job, CareersArtifacts.Fit, CareersArtifacts.SearchProfile], tailor.Inputs);
        Assert.Equal((CareersAgents.CoverLetterWriter, CareersArtifacts.CoverLetter), (letter.Agent!.Key, letter.Output));
        Assert.Equal(
            [CareersArtifacts.MasterCv, CareersArtifacts.Job, CareersArtifacts.Fit, CareersArtifacts.TailoredCv, CareersArtifacts.SearchProfile],
            letter.Inputs);

        foreach (var (stage, guard, checker, jobType) in new[]
        {
            (tailor, CareersRules.CvTraceability, CareersAgents.CvFactChecker, CareersJobTypes.CvFactCheck),
            (letter, CareersRules.LetterTraceability, CareersAgents.LetterFactChecker, CareersJobTypes.LetterFactCheck),
        })
        {
            Assert.Equal([guard, null], stage.Validate.Select(v => v.Rule));
            Assert.Equal([null, checker], stage.Validate.Select(v => v.Agent));
            Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), stage.OnInvalid);
            Assert.Equal(new FeedbackInjectionDefinition(true, 20), stage.Feedback);
            var binding = Assert.Single(stage.Agents);
            Assert.Equal(
                (checker, jobType, CareersPrompts.FactChecker),
                (binding.Key, binding.JobType, binding.Prompt));
            Assert.Equal([CareersArtifacts.MasterCv, CareersArtifacts.Job], binding.Inputs);
        }
    }

    [Fact]
    public void FR387_FR388_FR389_render_review_gate_and_track()
    {
        var stages = Stages(CareersPack.ApplicationPipelineId);
        var render = stages["render"];
        var review = stages["review"];
        var track = stages["track"];

        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Render, CareersRules.RenderApplication), CareersArtifacts.ApplicationPack), (render.Handler, render.Output));
        Assert.Equal(
            [CareersArtifacts.TailoredCv, CareersArtifacts.CoverLetter, CareersArtifacts.CandidateContact, CareersArtifacts.Job, CareersArtifacts.Fit],
            render.Inputs);

        var gate = review.Gate!;
        Assert.Equal((CareersGates.ApplicationApproval, CareersArtifacts.ApplicationPack), (gate.Type, gate.Approves));
        Assert.Equal([ApprovalMode.Strict, ApprovalMode.Advisory], gate.Modes);
        Assert.Equal("tailor", review.OnReject!.To);
        Assert.Equal(IterationCap.Fixed(4), review.OnReject.MaxIterations);

        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Compute, CareersRules.Track), CareersArtifacts.ApplicationRecord), (track.Handler, track.Output));
        Assert.Equal([CareersArtifacts.Job, CareersArtifacts.Fit, CareersArtifacts.JobPosting, CareersArtifacts.Submission], track.Inputs);
        Assert.Equal<StageRequirement>([new InputRequirement(CareersArtifacts.Submission)], track.Requires);
    }

    [Fact]
    public void FR380_declares_the_interview_and_offer_outcomes_on_assess()
    {
        var outcomes = Definition(CareersPack.ApplicationPipelineId).Outcomes;

        Assert.Equal(["interview", "offer"], outcomes.Select(o => o.Metric));
        Assert.All(outcomes, o =>
        {
            Assert.Equal(OutcomeScoreKind.ProbabilityBrier, o.Kind);
            Assert.Equal("assess", o.TargetStage);
            Assert.Equal(CareersArtifacts.FitAssessment, o.Prediction!.Artifact);
        });
        Assert.Equal(["interviewProbability", "offerProbability"], outcomes.Select(o => o.Prediction!.Path));
    }

    [Fact]
    public void FR390_digest_reads_completed_applications_of_30_days_with_outcomes_on_a_schedule_with_no_gates()
    {
        var registry = Registry();
        var definition = Definition(CareersPack.DigestPipelineId);
        var stats = definition.Stages[0];
        var write = definition.Stages[1];

        Assert.Equal([TriggerKind.Manual, TriggerKind.Schedule], definition.DeclaredTriggers.Select(t => t.Kind));
        Assert.True(TriggerChecks.Pipeline(registry, CareersPack.DigestPipelineId, TriggerKind.Schedule).IsSuccess);
        Assert.Equal((RuleHandlers.Name(UserPackRuleType.Compute, CareersRules.DigestStats), CareersArtifacts.DigestStats), (stats.Handler, stats.Output));
        // FR-621 (1.1.0): the rule declares the list it reads.
        var runs = registry.RulesOf(CareersPack.PackId).Rules[CareersRules.DigestStats].Inputs!.Entries.Single(i => i.Kind == DeclaredInputKind.FromRuns).FromRuns!;
        Assert.Equal(
            (CareersPack.ApplicationPipelineId, CareersArtifacts.ApplicationRecord, "30d", GenericRunStatus.Completed, true),
            (runs.Pipeline, runs.Artifact, runs.Window, runs.Status, runs.WithOutcomes));
        Assert.Equal((CareersAgents.DigestWriter, CareersArtifacts.Digest), (write.Agent!.Key, write.Output));
        Assert.Equal([CareersArtifacts.DigestStats], write.Inputs);
        Assert.Equal(ArtifactFormat.Markdown, definition.FindArtifact(CareersArtifacts.Digest)!.Format);
        Assert.All(definition.Stages, s => Assert.Null(s.Gate));
    }

    [Fact]
    public void FR388_the_pack_registers_no_tools_and_no_external_handlers_and_no_stage_lists_tools()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);

        Assert.Empty(pack.Tools);
        // FR-621 (1.1.0): every handler is a rule, so the pack registers none.
        Assert.Empty(pack.Handlers);
        Assert.Empty(pack.ExternalHandlers);
        Assert.Empty(pack.ExternalTools);
        foreach (var pipeline in new[] { CareersPack.ApplicationPipelineId, CareersPack.DigestPipelineId })
        {
            foreach (var stage in Definition(pipeline).Stages)
            {
                Assert.Empty(stage.Agent?.Tools ?? []);
                Assert.All(stage.Agents, binding => Assert.Empty(binding.Tools));
            }

            var yaml = CareersPack.ReadText(EmbeddedPack.PipelinesFolder + pipeline + ".pipeline.yaml");
            Assert.DoesNotContain("tools:", yaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FR378_the_pack_registers_its_schemas_prompts_guards_handlers_and_job_type()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);

        Assert.Equal(CareersPack.PackId, pack.PackId);
        Assert.Equal(CareersArtifacts.Json.Select(CareersArtifacts.SchemaOf).Order(StringComparer.Ordinal), pack.Schemas.Keys.Order(StringComparer.Ordinal));
        Assert.All(pack.Schemas.Values, json => JsonDocument.Parse(json).Dispose());
        Assert.Equal(CareersPrompts.All.Order(StringComparer.Ordinal), pack.Prompts.Keys.Order(StringComparer.Ordinal));
        Assert.All(pack.Prompts, p => Assert.True(PromptTemplate.Parse(p.Key["careers.".Length..], p.Value).IsSuccess, p.Key));
        // FR-621 (1.1.0): every guard and handler is a rule; the pack registers none.
        Assert.Empty(pack.Guards);
        Assert.Empty(pack.Handlers);

        // FR-518 (1.0.0): the converted items are rules of the pack, which load with their examples passing.
        // FR-623: the folder's rule files register in file name order.
        Assert.Equal(CareersRules.All.Select(r => r + ".rule.yaml").Order(StringComparer.Ordinal), pack.Rules.Select(r => r.Name));
        Assert.Equal(CareersRules.All.Order(StringComparer.Ordinal), registry.RulesOf(CareersPack.PackId).Rules.Keys.Order(StringComparer.Ordinal));
        Assert.True(registry.IsValid, string.Join(" | ", registry.Errors.Select(e => e.Error.ToString())));
    }

    [Fact]
    public void FR378_each_agent_prompt_serves_its_stage()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);
        string[] contexts = [CareersPrompts.StageIdContext];

        foreach (var pipeline in new[] { CareersPack.ApplicationPipelineId, CareersPack.DigestPipelineId })
        {
            Assert.All(Definition(pipeline).Stages.Where(s => s.Agent is not null), stage =>
                Assert.Null(AgentPromptPlaceholders.Problem(stage, pack.Prompts[stage.Agent!.Prompt!], contexts)));
        }
    }

    [Fact]
    public void FR378_the_keys_match_the_definitions()
    {
        var application = Definition(CareersPack.ApplicationPipelineId);
        var digest = Definition(CareersPack.DigestPipelineId);
        var agents = application.Stages.Concat(digest.Stages)
            .SelectMany(s => s.Agents.Select(b => b.Key).Prepend(s.Agent?.Key))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal);
        var artifacts = application.Artifacts.Concat(digest.Artifacts).Select(a => a.Key);

        Assert.Equal(CareersAgents.All.Order(StringComparer.Ordinal), agents.Order(StringComparer.Ordinal));
        Assert.Equal(CareersArtifacts.Json.Concat(CareersArtifacts.Markdown).Order(StringComparer.Ordinal), artifacts.Order(StringComparer.Ordinal));
    }
}
