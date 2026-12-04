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
    public void FR459_canvas_mode_is_refused_until_the_canvas_editor_and_yaml_mode_needs_yaml()
    {
        Assert.Equal("mode", UserPackEdits.CheckPipeline(UserPackPipelineMode.Canvas, null)!.Field);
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
}
