using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-452, FR-453, FR-454, FR-458, FR-459, §4.103 (1.0.0): editing a user pack's components.</summary>
public sealed class UserPackEditsTests
{
    [Fact]
    public void FR453_a_changed_prompt_raises_the_prompt_version_from_3_to_4() =>
        Assert.Equal(4, UserPackEdits.NextPromptVersion("Write a post.", 3, "Write a short post."));

    [Theory]
    [InlineData("Write a post.", "Write a post.")]
    [InlineData("Write\na post.", "Write\r\na post.")]
    public void FR453_a_title_only_save_keeps_prompt_version_3(string saved, string sent) =>
        Assert.Equal(3, UserPackEdits.NextPromptVersion(saved, 3, sent));

    [Fact]
    public void FR453_an_agent_lists_only_the_packs_own_tools_once()
    {
        Assert.Null(UserPackEdits.CheckAgentTools(["lookup"], ["lookup"]));
        Assert.Equal("tools", UserPackEdits.CheckAgentTools(["sdlc.read-file"], ["lookup"])!.Field);
        Assert.Equal("tools", UserPackEdits.CheckAgentTools(["lookup", "lookup"], ["lookup"])!.Field);
    }

    [Fact]
    public void FR454_a_schema_only_on_json_and_a_skeleton_only_on_markdown()
    {
        Assert.Null(UserPackEdits.CheckTemplate(UserPackArtifactFormat.Json, hasSchema: true, hasSkeleton: false));
        Assert.Null(UserPackEdits.CheckTemplate(UserPackArtifactFormat.Markdown, hasSchema: false, hasSkeleton: true));
        Assert.Equal("schema", UserPackEdits.CheckTemplate(UserPackArtifactFormat.Text, hasSchema: true, hasSkeleton: false)!.Field);
        Assert.Equal("skeleton", UserPackEdits.CheckTemplate(UserPackArtifactFormat.Json, hasSchema: false, hasSkeleton: true)!.Field);
    }

    [Fact]
    public void FR459_canvas_mode_needs_a_document_object_and_yaml_mode_needs_yaml()
    {
        Assert.Equal("canvas", UserPackEdits.CheckPipeline(UserPackPipelineMode.Canvas, null)!.Field);
        Assert.Equal("canvas", UserPackEdits.CheckPipeline(UserPackPipelineMode.Canvas, null, "[]")!.Field);
        Assert.Null(UserPackEdits.CheckPipeline(UserPackPipelineMode.Canvas, null, CanvasFixture.Document));
        Assert.Equal("yaml", UserPackEdits.CheckPipeline(UserPackPipelineMode.Yaml, " ")!.Field);
        Assert.Null(UserPackEdits.CheckPipeline(UserPackPipelineMode.Yaml, PipelineYaml));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void FR452_a_title_is_required(string? title) =>
        Assert.Equal("VALIDATION", UserPackEdits.CheckTitle(title, 200)!.Code);

    [Fact]
    public void FR458_a_flows_config_is_an_object()
    {
        Assert.Null(UserPackEdits.CheckFlowConfig(isObject: true));
        Assert.Equal("config", UserPackEdits.CheckFlowConfig(isObject: false)!.Field);
    }

    [Fact]
    public void FR452_4_103_the_pipelines_using_a_component_block_its_delete()
    {
        Assert.Equal(["triage"], UserPackUsage.PipelinesUsing(Content, PackComponentKind.Agent, "writer"));
        Assert.Equal(["triage"], UserPackUsage.PipelinesUsing(Content, PackComponentKind.Agent, "editor"));
        Assert.Equal(["triage"], UserPackUsage.PipelinesUsing(Content, PackComponentKind.ArtifactTemplate, "post_draft"));
        Assert.Equal(["triage"], UserPackUsage.PipelinesUsing(Content, PackComponentKind.Tool, "lookup"));
        Assert.Empty(UserPackUsage.PipelinesUsing(Content, PackComponentKind.Agent, "critic"));
    }

    [Fact]
    public void FR453_FR458_an_agent_is_used_by_its_pipelines_in_key_order_then_its_flows()
    {
        var content = Content with
        {
            Pipelines = [Triage with { Key = "zeta" }, Triage, Triage with { Key = "alpha" }],
            Flows =
            [
                new UserPackFlow("panel", "Panel", UserPackFlowKind.Map, """{"agent":"writer","reducer":"editor"}"""),
                new UserPackFlow("drafts", "Drafts", UserPackFlowKind.Variants, """{"agent":"writer","count":2,"select":"gate"}"""),
            ],
        };

        var users = UserPackUsage.UsersOf(content);

        Assert.Equal(["alpha", "triage", "zeta", "flow drafts", "flow panel"], users.Of(PackComponentKind.Agent, "writer"));
        Assert.Equal(["alpha", "triage", "zeta", "flow panel"], users.Of(PackComponentKind.Agent, "editor"));
        Assert.Empty(users.Of(PackComponentKind.Agent, "critic"));
    }

    [Fact]
    public void FR454_a_template_is_used_by_the_pipelines_that_declare_it_and_FR458_a_flow_by_none_until_the_canvas()
    {
        var content = Content with
        {
            Flows = [new UserPackFlow("drafts", "Drafts", UserPackFlowKind.Variants, """{"agent":"writer","count":2,"select":"gate"}""")],
        };

        var users = UserPackUsage.UsersOf(content);

        Assert.Equal(["triage"], users.Of(PackComponentKind.ArtifactTemplate, "brief"));
        Assert.Equal(["triage"], users.Of(PackComponentKind.ArtifactTemplate, "post_draft"));
        Assert.Empty(users.Of(PackComponentKind.Flow, "drafts"));
    }

    [Fact]
    public void FR453_a_pipeline_that_doesnt_parse_uses_nothing_and_a_key_only_in_its_text_isnt_a_use()
    {
        var content = Content with
        {
            Pipelines =
            [
                Triage,
                new UserPackPipeline("broken", "Broken", UserPackPipelineMode.Yaml, null, PipelineYaml.Replace("stages:", "stages: [", StringComparison.Ordinal)),
                new UserPackPipeline("mention", "Mention", UserPackPipelineMode.Yaml, null, PipelineYaml.Replace("title: Triage", "title: Triage by critic", StringComparison.Ordinal)),
            ],
        };

        var users = UserPackUsage.UsersOf(content);

        Assert.Equal(["mention", "triage"], users.Of(PackComponentKind.Agent, "writer"));
        Assert.Empty(users.Of(PackComponentKind.Agent, "critic"));
    }

    [Fact]
    public void FR455_a_tool_is_used_by_its_pipelines_then_the_agents_that_may_call_it()
    {
        var users = UserPackUsage.UsersOf(Content);

        Assert.Equal(["triage", "agent writer"], users.Of(PackComponentKind.Tool, "lookup"));
        Assert.Equal(["triage"], users.PipelinesOf(PackComponentKind.Tool, "lookup"));
    }
}
