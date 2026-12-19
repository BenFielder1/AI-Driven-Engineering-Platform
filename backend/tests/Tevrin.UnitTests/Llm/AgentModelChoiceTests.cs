using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>
/// FR-606–FR-610 (1.1.0, §4.132): a model per agent from any provider. The worked cases of §4.132: the project default
/// is Anthropic / claude-opus-5-5 and the project binds an Anthropic and a Gemini connection.
/// </summary>
public sealed class AgentModelChoiceTests
{
    private static readonly LlmChoice Default = new(LlmProvider.Anthropic, "claude-opus-5-5");
    private static readonly DateOnly Today = new(2026, 12, 19);

    private static bool AnthropicAndGemini(LlmProvider provider) => provider is LlmProvider.Anthropic or LlmProvider.Gemini;

    private static LlmResolution Build(string agent, IReadOnlyDictionary<string, LlmChoice> choices) =>
        AgentModelRules.Resolve(agent, Default.Provider, Default.Model, choices, AnthropicAndGemini);

    // ---------- §4.132 worked cases ----------

    [Fact]
    public void FR607_4_132_Idea_refinement_with_no_choice_uses_the_project_default()
    {
        var resolution = Build(SdlcAgents.IdeaRefinement, new Dictionary<string, LlmChoice>());

        Assert.Equal((Default, LlmResolutionRule.ProjectDefault, false), (resolution.Choice, resolution.Rule, resolution.Refuses));
    }

    [Fact]
    public void FR607_4_132_The_planner_on_Gemini_runs_on_the_bound_Gemini_connection()
    {
        var choices = new Dictionary<string, LlmChoice> { [SdlcAgents.PlanGenerator] = new(LlmProvider.Gemini, "gemini-4-carbon") };

        var resolution = Build(SdlcAgents.PlanGenerator, choices);

        Assert.Equal((new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), LlmResolutionRule.ProjectAgentChoice, false), (resolution.Choice, resolution.Rule, resolution.Refuses));
    }

    [Fact]
    public void FR610_4_132_Code_review_on_OpenAI_without_an_OpenAI_connection_refuses_the_start_naming_the_agent_and_provider()
    {
        var choices = new Dictionary<string, LlmChoice> { [SdlcAgents.CodeReview] = new(LlmProvider.Openai, "gpt-6.2-sol") };

        var resolution = Build(SdlcAgents.CodeReview, choices);
        var refused = LlmResolutionRules.CheckStart([(SdlcAgents.CodeReview, resolution)], Today, _ => null, AgentModelRules.Title);

        Assert.True(resolution.Refuses);
        Assert.Equal(EngineErrorCodes.ProviderNotConfigured, refused!.Code);
        Assert.Contains("Code review (OpenAI)", refused.Message, StringComparison.Ordinal);
        Assert.Equal([new AgentLlmProblem("code_review", LlmProvider.Openai, "gpt-6.2-sol")], refused.LlmProblems);
        Assert.Equal(["code_review: openai"], refused.Details);
    }

    [Fact]
    public void FR607_4_132_The_build_fixer_uses_the_code_review_choice()
    {
        var choices = new Dictionary<string, LlmChoice> { [SdlcAgents.CodeReview] = new(LlmProvider.Gemini, "gemini-4-carbon") };

        var resolution = Build(SdlcAgents.BuildFix, choices);

        Assert.Equal((new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), LlmResolutionRule.ProjectAgentChoice), (resolution.Choice, resolution.Rule));
    }

    [Fact]
    public void FR609_4_132_An_own_pack_agent_on_Gemini_runs_on_Gemini()
    {
        var resolution = LlmResolutionRules.Resolve(
            LlmProjectScope.OwnPack, new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), Default, AnthropicAndGemini, _ => true);

        Assert.Equal((new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), LlmResolutionRule.PackAgentChoice, false), (resolution.Choice, resolution.Rule, resolution.Refuses));
    }

    [Fact]
    public void FR609_4_132_An_installed_pack_agent_on_xAI_without_a_connection_falls_back_to_the_default()
    {
        var resolution = LlmResolutionRules.Resolve(
            LlmProjectScope.Installed, new LlmChoice(LlmProvider.Xai, "grok-4.7"), Default, AnthropicAndGemini, _ => true);

        Assert.Equal((Default, LlmResolutionRule.ProjectDefault, false), (resolution.Choice, resolution.Rule, resolution.Refuses));
    }

    [Fact]
    public void FR609_4_132_rule_3_An_installed_pack_agent_keeps_its_choice_only_when_the_model_is_offered()
    {
        var gemini = new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon");

        var offered = LlmResolutionRules.Resolve(LlmProjectScope.Installed, gemini, Default, AnthropicAndGemini, _ => true);
        var notOffered = LlmResolutionRules.Resolve(LlmProjectScope.Installed, gemini, Default, AnthropicAndGemini, _ => false);

        Assert.Equal((gemini, LlmResolutionRule.OfferedAgentChoice), (offered.Choice, offered.Rule));
        Assert.Equal((Default, LlmResolutionRule.ProjectDefault), (notOffered.Choice, notOffered.Rule));
    }

    [Fact]
    public void FR609_An_own_pack_agent_without_a_connection_refuses_rather_than_falling_back()
    {
        var resolution = LlmResolutionRules.Resolve(LlmProjectScope.OwnPack, new LlmChoice(LlmProvider.Xai, "grok-4.7"), Default, AnthropicAndGemini, _ => true);

        Assert.Equal((new LlmChoice(LlmProvider.Xai, "grok-4.7"), true), (resolution.Choice, resolution.Refuses));
    }

    // ---------- FR-606: the project default ----------

    [Fact]
    public void FR606_Agents_without_a_choice_follow_a_change_of_the_project_default()
    {
        var choices = new Dictionary<string, LlmChoice> { [SdlcAgents.PlanGenerator] = new(LlmProvider.Gemini, "gemini-4-carbon") };

        var before = AgentModelRules.Resolve(SdlcAgents.SpecGenerator, LlmProvider.Anthropic, "claude-opus-5-5", choices, _ => true);
        var after = AgentModelRules.Resolve(SdlcAgents.SpecGenerator, LlmProvider.Openai, "gpt-6.2-sol", choices, _ => true);
        var planner = AgentModelRules.Resolve(SdlcAgents.PlanGenerator, LlmProvider.Openai, "gpt-6.2-sol", choices, _ => true);

        Assert.Equal(new LlmChoice(LlmProvider.Anthropic, "claude-opus-5-5"), before.Choice);
        Assert.Equal(new LlmChoice(LlmProvider.Openai, "gpt-6.2-sol"), after.Choice);
        Assert.Equal(new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), planner.Choice); // a choice stays
    }

    [Fact]
    public void FR610_The_project_default_without_a_connection_refuses_the_start_naming_the_agents_on_it()
    {
        var spec = AgentModelRules.Resolve(SdlcAgents.SpecGenerator, LlmProvider.Openai, "gpt-6.2-sol", null, _ => false);
        var plan = AgentModelRules.Resolve(SdlcAgents.PlanGenerator, LlmProvider.Openai, "gpt-6.2-sol", null, _ => false);

        var refused = LlmResolutionRules.CheckStart([("spec_generator", spec), ("plan_generator", plan)], Today, _ => null, AgentModelRules.Title);

        Assert.Equal((LlmResolutionRule.ProjectDefault, false, true), (spec.Rule, spec.HasConnection, spec.Refuses));
        Assert.Equal(EngineErrorCodes.ProviderNotConfigured, refused!.Code);
        Assert.Contains("Spec generator (OpenAI); Plan generator (OpenAI)", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR610_A_keyless_default_provider_is_always_usable()
    {
        bool KeylessOnly(LlmProvider p) => p is LlmProvider.Ollama or LlmProvider.Fake;

        var ollama = AgentModelRules.Resolve(SdlcAgents.SpecGenerator, LlmProvider.Ollama, "qwen2.5-coder", null, KeylessOnly);
        var fake = AgentModelRules.Resolve(SdlcAgents.CodeReview, LlmProvider.Fake, "fake-1", null, KeylessOnly);

        Assert.False(ollama.Refuses);
        Assert.False(fake.Refuses);
    }

    [Theory]
    [InlineData(Tevrin.Domain.Lifecycle.Phase.Specification, new[] { "spec_generator" })]
    [InlineData(Tevrin.Domain.Lifecycle.Phase.Planning, new[] { "plan_generator" })]
    [InlineData(Tevrin.Domain.Lifecycle.Phase.Review, new[] { "code_review" })]
    [InlineData(Tevrin.Domain.Lifecycle.Phase.Execution, new string[0])]
    [InlineData(Tevrin.Domain.Lifecycle.Phase.Release, new string[0])]
    [InlineData(Tevrin.Domain.Lifecycle.Phase.Refinement, new string[0])]
    public void FR610_Entering_a_stage_that_queues_an_agent_checks_that_agent(Tevrin.Domain.Lifecycle.Phase entered, string[] agents)
    {
        Assert.Equal(agents, AgentModelRules.AgentsEntering(Tevrin.UnitTests.Lifecycle.Sdlc.Definition, entered));
    }

    [Fact]
    public void FR607_The_agents_a_whole_run_starts_are_every_settable_agent_and_the_build_fixer()
    {
        Assert.Equal(
            ["idea_refinement", "spec_generator", "plan_generator", "code_generator", "code_review", "stack_analyst", "build_fix"],
            AgentModelRules.AgentsOfRun);
        Assert.Equal("Code review", AgentModelRules.Title(SdlcAgents.CodeReview));
    }

    // ---------- FR-610: retired models ----------

    [Fact]
    public void FR610_A_model_past_its_retirement_date_refuses_the_start_with_MODEL_UNAVAILABLE()
    {
        var sonnet5 = new LlmResolution(new LlmChoice(LlmProvider.Anthropic, "claude-sonnet-5"), LlmResolutionRule.ProjectAgentChoice, true);

        var before = LlmResolutionRules.CheckStart([("code_review", sonnet5)], new DateOnly(2027, 6, 29), c => ModelCatalog.Find(c.Provider, c.Model)?.RetiresOn, AgentModelRules.Title);
        var on = LlmResolutionRules.CheckStart([("code_review", sonnet5)], new DateOnly(2027, 6, 30), c => ModelCatalog.Find(c.Provider, c.Model)?.RetiresOn, AgentModelRules.Title);

        Assert.Null(before);
        Assert.Equal(EngineErrorCodes.ModelUnavailable, on!.Code);
        Assert.Equal("claude-sonnet-5 isn't available. Choose another model for Code review.", on.Message);
        Assert.Equal([new AgentLlmProblem("code_review", LlmProvider.Anthropic, "claude-sonnet-5")], on.LlmProblems);
    }

    [Fact]
    public void FR610_A_missing_connection_is_reported_before_a_retired_model_and_each_agent_once()
    {
        var openAi = new LlmResolution(new LlmChoice(LlmProvider.Openai, "gpt-6.2-sol"), LlmResolutionRule.ProjectAgentChoice, false);
        var retired = new LlmResolution(new LlmChoice(LlmProvider.Anthropic, "claude-sonnet-5"), LlmResolutionRule.ProjectAgentChoice, true);

        var refused = LlmResolutionRules.CheckStart(
            [("code_review", openAi), ("build_fix", openAi), ("code_review", openAi), ("planner", retired)],
            new DateOnly(2028, 1, 1),
            c => ModelCatalog.Find(c.Provider, c.Model)?.RetiresOn,
            AgentModelRules.Title);

        Assert.Equal(EngineErrorCodes.ProviderNotConfigured, refused!.Code);
        Assert.Equal(["code_review", "build_fix"], refused.LlmProblems.Select(p => p.Agent));
    }

    [Fact]
    public void FR610_Runnable_agents_pass_the_start_check()
    {
        Assert.Null(LlmResolutionRules.CheckStart(
            [("a", new LlmResolution(Default, LlmResolutionRule.ProjectDefault, true))], Today, c => ModelCatalog.Find(c.Provider, c.Model)?.RetiresOn));
    }

    // ---------- FR-607: settings ----------

    [Fact]
    public void FR607_Settings_accept_a_choice_per_settable_agent_and_drop_null_entries()
    {
        var result = LlmAgentSettingsRules.Validate(
            [new("plan_generator", LlmProvider.Gemini, " gemini-4-carbon "), new("code_review", null, null)], buildProject: true, _ => true);

        Assert.Equal(new Dictionary<string, LlmChoice> { ["plan_generator"] = new(LlmProvider.Gemini, "gemini-4-carbon") }, result.Value);
    }

    [Theory]
    [InlineData("reviewer", LlmProvider.Anthropic, "m", "agents.reviewer")]
    [InlineData("build_fix", LlmProvider.Anthropic, "m", "agents.build_fix")]
    [InlineData("code_review", null, "m", "agents.code_review.provider")]
    [InlineData("code_review", LlmProvider.Anthropic, "  ", "agents.code_review.model")]
    public void FR607_Invalid_agent_choices_are_VALIDATION(string agent, LlmProvider? provider, string model, string path)
    {
        var result = LlmAgentSettingsRules.Validate([new(agent, provider, model)], buildProject: true, _ => true);

        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.StartsWith(path + ":", Assert.Single(result.Error.Details), StringComparison.Ordinal);
    }

    [Fact]
    public void FR608_An_engine_project_has_no_Build_agents_list()
    {
        var result = LlmAgentSettingsRules.Validate([new("code_review", LlmProvider.Anthropic, "m")], buildProject: false, _ => true);

        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
    }

    [Fact]
    public void FR607_A_choice_on_a_disabled_provider_is_LLM_PROVIDER_UNAVAILABLE()
    {
        var result = LlmAgentSettingsRules.Validate([new("code_review", LlmProvider.Xai, "grok-4.7")], buildProject: true, p => p != LlmProvider.Xai);

        Assert.Equal(ErrorCodes.LlmProviderUnavailable, result.Error!.Code);
    }

    [Fact]
    public void FR607_Saving_a_choice_on_a_provider_without_a_connection_is_PROVIDER_NOT_CONFIGURED()
    {
        var choices = new Dictionary<string, LlmChoice> { ["code_review"] = new(LlmProvider.Openai, "gpt-6.2-sol") };

        var result = LlmAgentSettingsRules.CheckUsable(choices, new HashSet<string> { "code_review" }, AnthropicAndGemini, Today);

        Assert.Equal(EngineErrorCodes.ProviderNotConfigured, result.Error!.Code);
    }

    [Fact]
    public void FR610_Only_a_newly_chosen_retired_model_is_refused_on_save()
    {
        var choices = new Dictionary<string, LlmChoice> { ["code_review"] = new(LlmProvider.Anthropic, "claude-sonnet-5") };
        var later = new DateOnly(2027, 7, 1);

        var kept = LlmAgentSettingsRules.CheckUsable(choices, new HashSet<string>(), AnthropicAndGemini, later);
        var chosen = LlmAgentSettingsRules.CheckUsable(choices, new HashSet<string> { "code_review" }, AnthropicAndGemini, later);

        Assert.True(kept.IsSuccess);
        Assert.Equal(EngineErrorCodes.ModelUnavailable, chosen.Error!.Code);
    }

    [Fact]
    public void FR607_modelsByAgent_maps_onto_choices_on_the_default_provider_and_back()
    {
        var candidates = LlmAgentSettingsRules.FromLegacy([("code_review", "gpt-6.2-sol"), ("plan_generator", null)], LlmProvider.Openai);
        var choices = new Dictionary<string, LlmChoice>
        {
            ["code_review"] = new(LlmProvider.Openai, "gpt-6.2-sol"),
            ["plan_generator"] = new(LlmProvider.Gemini, "gemini-4-carbon"),
        };

        Assert.Equal([new AgentChoiceCandidate("code_review", LlmProvider.Openai, "gpt-6.2-sol"), new AgentChoiceCandidate("plan_generator", null, null)], candidates);
        Assert.Equal(new Dictionary<string, string> { ["code_review"] = "gpt-6.2-sol" }, AgentModelRules.LegacyModels(choices, LlmProvider.Openai));
    }

    // ---------- FR-609: saved pack agent models ----------

    [Fact]
    public void FR609_A_saved_model_without_a_provider_is_matched_by_the_catalog()
    {
        var saved = LlmResolutionRules.Saved(null, "gemini-4-carbon", m => ModelCatalog.Find(m)?.Provider);

        Assert.Equal((new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), (string?)null), (saved.Choice, saved.Warning));
    }

    [Fact]
    public void FR609_A_saved_model_the_catalog_doesnt_know_is_kept_with_a_warning()
    {
        var saved = LlmResolutionRules.Saved(null, "my-finetune", m => ModelCatalog.Find(m)?.Provider);

        Assert.Equal((null, "my-finetune"), (saved.Choice, saved.Model));
        Assert.Contains("my-finetune", saved.Warning, StringComparison.Ordinal);
    }

    [Fact]
    public void FR609_No_saved_model_is_the_project_default_and_a_provider_and_model_are_the_choice()
    {
        Assert.Equal(new SavedAgentLlm(null, null, null), LlmResolutionRules.Saved(null, " ", _ => null));
        Assert.Equal(new LlmChoice(LlmProvider.Xai, "grok-4.7"), LlmResolutionRules.Saved(LlmProvider.Xai, "grok-4.7", _ => null).Choice);
    }
}
