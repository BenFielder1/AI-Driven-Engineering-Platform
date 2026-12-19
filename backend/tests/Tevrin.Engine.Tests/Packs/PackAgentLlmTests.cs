using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// FR-609 (1.1.0): a pack agent's <c>llm</c> (the project default, or a provider and model) in the snapshot and the
/// compiled definition, written only when set, so a 1.0.0 pack keeps its content and definition hashes byte for byte.
/// </summary>
public sealed class PackAgentLlmTests
{
    private static readonly UserPackAgent GeminiEditor = Editor with { Model = "gemini-4-carbon", Provider = LlmProvider.Gemini };

    [Fact]
    public void FR609_A_1_0_0_pack_without_providers_keeps_its_snapshot_json_and_content_hash()
    {
        var snapshot = PackSnapshot.From(Content, Definitions());

        Assert.DoesNotContain("\"provider\"", snapshot.Json, StringComparison.Ordinal);
        Assert.Equal(PackSnapshot.From(Content with { Agents = [Writer, Editor] }, Definitions()).ContentHash, snapshot.ContentHash);
    }

    [Fact]
    public void FR609_A_1_0_0_pack_without_providers_keeps_its_definition_and_definition_hash()
    {
        var definition = Parse(PipelineYaml);

        var compiled = UserPackAgents.WithAgentChoices(definition, Content.Agents);

        Assert.Same(definition, compiled);
        Assert.DoesNotContain("\"provider\"", DefinitionHash.CanonicalJson(compiled), StringComparison.Ordinal);
    }

    [Fact]
    public void FR609_A_provider_choice_is_written_to_the_snapshot_and_changes_the_hash()
    {
        var chosen = Content with { Agents = [Writer, GeminiEditor] };

        var snapshot = PackSnapshot.From(chosen, Definitions());

        Assert.Contains("\"provider\":\"gemini\"", snapshot.Json, StringComparison.Ordinal);
        Assert.NotEqual(PackSnapshot.From(Content, Definitions()).ContentHash, snapshot.ContentHash);
    }

    [Fact]
    public void FR609_A_validator_binding_follows_its_own_agents_choice()
    {
        var definition = Parse(PipelineYaml);

        var compiled = UserPackAgents.WithAgentChoices(definition, [Writer, GeminiEditor]);

        var draft = compiled.Stages.Single(s => s.Id == "draft");
        var editor = draft.Agents.Single(b => b.Key == "editor");
        Assert.Equal((LlmProvider.Gemini, "gemini-4-carbon"), (editor.Provider!.Value, editor.Model));
        Assert.Null(draft.Agent!.Provider); // the writer has no choice: the project default
        Assert.Contains("\"provider\":\"gemini\"", DefinitionHash.CanonicalJson(compiled), StringComparison.Ordinal);
        Assert.Contains(("editor", (LlmChoice?)new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon")), AgentLlmChoices.AllOf(compiled));
    }

    [Fact]
    public void FR609_A_model_the_yaml_wrote_isnt_overridden()
    {
        var yaml = Edit("{ key: writer, prompt: writer, tools: [lookup] }", "{ key: writer, prompt: writer, tools: [lookup], model: claude-opus-5-5 }");
        var writer = Writer with { Model = "gemini-4-carbon", Provider = LlmProvider.Gemini };

        var compiled = UserPackAgents.WithAgentChoices(Parse(yaml), [writer, Editor]);

        var agent = compiled.Stages.Single(s => s.Id == "draft").Agent!;
        Assert.Equal(("claude-opus-5-5", (LlmProvider?)null), (agent.Model, agent.Provider));
    }

    [Fact]
    public void FR609_The_loader_reads_a_stage_agents_and_a_bindings_provider()
    {
        var yaml = Edit("{ key: writer, prompt: writer, tools: [lookup] }", "{ key: writer, prompt: writer, tools: [lookup], provider: xai, model: grok-4.7 }");
        yaml = Edit("{ key: editor, job_type: triage.editor, inputs: [post_draft] }", "{ key: editor, job_type: triage.editor, inputs: [post_draft], provider: gemini, model: gemini-4-carbon }", yaml);

        var draft = Parse(yaml).Stages.Single(s => s.Id == "draft");

        Assert.Equal((LlmProvider.Xai, "grok-4.7"), (draft.Agent!.Provider!.Value, draft.Agent.Model));
        var editor = draft.Agents.Single();
        Assert.Equal((LlmProvider.Gemini, "gemini-4-carbon"), (editor.Provider!.Value, editor.Model));
    }

    [Fact]
    public void FR609_A_model_alone_is_matched_to_its_provider_by_the_catalog_and_an_unknown_one_has_no_choice()
    {
        var known = new AgentStageDefinition("a", null, "gemini-4-carbon", [], "job");
        var unknown = new AgentStageDefinition("a", null, "gpt-x", [], "job");

        Assert.Equal(new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), AgentLlmChoices.Of(known));
        Assert.Null(AgentLlmChoices.Of(unknown));
    }

    [Fact]
    public void FR609_A_binding_of_a_1_0_0_agent_follows_its_own_agents_catalog_matched_model_without_changing_the_hash()
    {
        // The editor is the draft stage's validator binding and also the review stage's agent with a model saved before
        // 1.1.0 (no provider); the binding carries no model, so at run time it follows the editor's own choice.
        var yaml = Edit("""
              - id: review
                title: Review
                status: review
            """, """
              - id: review
                title: Review
                status: review
                agent: { key: editor, prompt: editor, model: gemini-4-carbon }
            """);
        var definition = Parse(yaml);
        var hash = DefinitionHash.Compute(definition);
        var binding = definition.Stages.Single(s => s.Id == "draft").Agents.Single(b => b.Key == "editor");

        var choice = AgentLlmChoices.For(definition, new AgentStageDefinition(binding.Key, null, binding.Model, [], binding.JobType));

        Assert.Equal(new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon"), choice);
        Assert.Contains(("editor", (LlmChoice?)new LlmChoice(LlmProvider.Gemini, "gemini-4-carbon")), AgentLlmChoices.AllOf(definition));
        Assert.Equal(hash, DefinitionHash.Compute(definition));
    }

    [Fact]
    public void FR609_A_binding_with_its_own_model_keeps_it()
    {
        var own = new AgentStageDefinition("editor", null, "grok-4.7", [], "job");

        Assert.Equal(new LlmChoice(LlmProvider.Xai, "grok-4.7"), AgentLlmChoices.For(Parse(PipelineYaml), own));
    }
}
