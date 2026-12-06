using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-453, FR-454, FR-464, FR-465, FR-466 (1.0.0): compiling a user pack and reading a version back.</summary>
public sealed class UserPackCompilerTests
{
    private static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static UserPackContent WithPipeline(string yaml) =>
        Content with { Pipelines = [Triage with { Yaml = yaml }] };

    [Fact]
    public void FR466_the_fixture_pack_compiles_to_a_snapshot()
    {
        var compiled = UserPackCompiler.Compile(Content, null, Official, TestContext.Current.CancellationToken);

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics));
        Assert.Equal(["triage"], compiled.Definitions.Keys);
        Assert.Equal(PackSnapshot.From(Content, compiled.Definitions).ContentHash, compiled.Snapshot!.ContentHash);
    }

    [Fact]
    public void FR464_a_binding_gets_the_user_agent_job_type_of_its_stage_whatever_the_yaml_wrote()
    {
        var compiled = UserPackCompiler.Compile(Content, null, Official, TestContext.Current.CancellationToken);

        var binding = Assert.Single(compiled.Definitions["triage"].Stages[0].Agents);
        Assert.Equal("user-agent.draft.editor", binding.JobType);
        Assert.Equal("user-agent.draft.editor", UserPackAgents.JobTypeOf("draft", "editor"));
    }

    [Fact]
    public void FR466_a_pipeline_naming_an_official_guard_is_invalid_with_DEF_USER_PACK_CODE()
    {
        var yaml = Edit("  - id: review\n    title: Review\n    status: review\n",
            "  - id: review\n    title: Review\n    status: review\n    validate:\n      - { guard: careers.cv-traceability }\n");

        var compiled = UserPackCompiler.Compile(WithPipeline(yaml), null, Official, TestContext.Current.CancellationToken);

        Assert.False(compiled.IsValid);
        Assert.Null(compiled.Snapshot);
        Assert.Contains(compiled.Diagnostics, d => d is { Pipeline: "triage", Code: DefinitionErrorCodes.UserPackCode });
        var problem = UserPackRuns.Invalid(compiled.Diagnostics);
        Assert.Equal("PACK_INVALID", problem.Code);
        Assert.Contains(problem.Details, d => d.StartsWith("DEF_USER_PACK_CODE at triage:", StringComparison.Ordinal));
    }

    [Fact]
    public void FR466_a_pipeline_named_after_an_official_pipeline_is_invalid()
    {
        var compiled = UserPackCompiler.Compile(WithPipeline(Edit("pipeline: triage", "pipeline: job-application")), null, Official, TestContext.Current.CancellationToken);

        Assert.False(compiled.IsValid);
    }

    [Fact]
    public void FR466_a_canvas_pipeline_and_broken_yaml_are_diagnostics()
    {
        var canvas = UserPackCompiler.Compile(Content with { Pipelines = [Triage with { Mode = UserPackPipelineMode.Canvas, Yaml = null }] }, null, Official, TestContext.Current.CancellationToken);
        var broken = UserPackCompiler.Compile(WithPipeline("pipeline: [oops"), null, Official, TestContext.Current.CancellationToken);

        Assert.Equal(DefinitionErrorCodes.Parse, Assert.Single(canvas.Diagnostics).Code);
        Assert.False(broken.IsValid);
    }

    [Fact]
    public void FR454_a_schema_must_be_valid_json_schema()
    {
        Assert.Null(UserPackCompiler.SchemaProblem("""{ "type": "object" }"""));
        Assert.NotNull(UserPackCompiler.SchemaProblem("""{ "type": 12 }"""));
        Assert.NotNull(UserPackCompiler.SchemaProblem("not json"));
    }

    [Fact]
    public void FR454_an_invalid_template_schema_is_a_compile_diagnostic_when_a_pipeline_uses_it()
    {
        var yaml = Edit("post_draft: { title: Post draft, format: json,", "post_draft: { title: Post draft, format: json, schema: post_draft.schema.json,");
        var content = WithPipeline(yaml) with { Artifacts = [Brief, PostDraft with { Schema = """{ "type": 12 }""" }] };

        Assert.True(UserPackCompiler.Compile(WithPipeline(yaml), null, Official, TestContext.Current.CancellationToken).IsValid);
        Assert.False(UserPackCompiler.Compile(content, null, Official, TestContext.Current.CancellationToken).IsValid);
    }

    [Theory]
    [InlineData("Write a post.", "Write a post.")]
    [InlineData("You are a writer.\n<!-- user -->\nWrite a post.", "Write a post.")]
    public void FR453_a_prompt_becomes_a_template_carrying_its_prompt_version(string prompt, string user)
    {
        var template = PromptTemplate.Parse("writer", UserPackAgents.TemplateSource(prompt, 4));

        Assert.True(template.IsSuccess);
        Assert.Equal("4", template.Value.Version);
        Assert.Contains(user, template.Value.User, StringComparison.Ordinal);
    }

    [Fact]
    public void FR464_a_version_reads_its_definitions_prompts_and_schemas_from_the_snapshot_only()
    {
        var yaml = Edit("post_draft: { title: Post draft, format: json,", "post_draft: { title: Post draft, format: json, schema: post_draft.schema.json,");
        var compiled = UserPackCompiler.Compile(WithPipeline(yaml), null, Official, TestContext.Current.CancellationToken);
        var version = UserPackVersion.FromSnapshot(compiled.Snapshot!)!;

        Assert.Equal("user." + compiled.Snapshot!.ContentHash, version.EnginePackId);
        Assert.Equal(DefinitionHash.Compute(compiled.Definitions["triage"]), version.Pipelines["triage"].Hash);
        Assert.Equal(version.EnginePackId, version.Pipelines["triage"].PackId);
        Assert.Equal(UserPackAgents.TemplateSource(Editor.Prompt, 2), version.Prompts["editor"]);
        Assert.Contains("\"required\"", version.Schemas["post_draft.schema.json"], StringComparison.Ordinal);
    }

    [Fact]
    public void FR464_a_stored_snapshot_written_differently_keeps_its_content_hash()
    {
        var snapshot = UserPackCompiler.Compile(Content, null, Official, TestContext.Current.CancellationToken).Snapshot!;
        var reformatted = System.Text.Json.JsonSerializer.Serialize(
            System.Text.Json.JsonDocument.Parse(snapshot.Json).RootElement, Indented);

        Assert.Equal(snapshot.ContentHash, PackSnapshot.FromStored(reformatted)!.ContentHash);
        Assert.Null(PackSnapshot.FromStored("not json"));
    }
    /// <summary>The one-stage pack the integration tests build through the API.</summary>
    public const string OneStageYaml = """
        pipeline: notes
        version: 1
        title: Notes
        triggers: [{ kind: manual }]
        approval_modes: [advisory]
        default_approval_mode: advisory
        concurrency: { runs: many }
        start: [draft]
        artifacts:
          note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }
        statuses:
          draft: { generic: active }
          done: { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: draft
            agent: { key: writer, prompt: writer }
            output: note
          - id: done
            title: Done
            status: done

        """;

    [Fact]
    public void FR466_a_one_stage_pack_compiles()
    {
        var content = new UserPackContent
        {
            Agents = [new UserPackAgent("writer", "Writer", "", "Write a short note.", 1, null, [])],
            Artifacts = [new UserPackArtifactTemplate("note", "Note", UserPackArtifactFormat.Markdown, null, null, ArtifactApproval.AutoLock, CascadeMode.Downstream, false, ArtifactScope.Run)],
            Pipelines = [new UserPackPipeline("notes", "Notes", UserPackPipelineMode.Yaml, null, OneStageYaml)],
        };

        var compiled = UserPackCompiler.Compile(content, null, Official, TestContext.Current.CancellationToken);

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics));
    }
    [Fact]
    public void FR466_a_project_scope_template_with_a_schema_compiles_and_FR453_the_agents_model_applies()
    {
        var yaml = OneStageYaml.Replace(
            "  note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }\n",
            "  note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }\n  profile: { title: Profile, format: json, schema: profile.schema.json, approval: required, cascade: none, scope: project }\n",
            StringComparison.Ordinal);
        var content = new UserPackContent
        {
            Agents = [new UserPackAgent("writer", "Writer", "", "Write a short note.", 1, "gpt-x", [])],
            Artifacts =
            [
                new UserPackArtifactTemplate("note", "Note", UserPackArtifactFormat.Markdown, null, null, ArtifactApproval.AutoLock, CascadeMode.Downstream, false, ArtifactScope.Run),
                new UserPackArtifactTemplate(
                    "profile", "Profile", UserPackArtifactFormat.Json, """{ "type": "object", "required": ["name"] }""", null,
                    ArtifactApproval.Required, CascadeMode.None, false, ArtifactScope.Project),
            ],
            Pipelines = [new UserPackPipeline("notes", "Notes", UserPackPipelineMode.Yaml, null, yaml)],
        };

        var compiled = UserPackCompiler.Compile(content, null, Official, TestContext.Current.CancellationToken);
        var pinned = UserPackCompiler.Compile(content with { Pipelines = [content.Pipelines[0] with { Yaml = yaml.Replace("prompt: writer }", "prompt: writer, model: gpt-y }", StringComparison.Ordinal) }] }, null, Official, TestContext.Current.CancellationToken);

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics));
        Assert.Equal("gpt-x", compiled.Definitions["notes"].Stages[0].Agent!.Model);
        Assert.Equal("gpt-y", pinned.Definitions["notes"].Stages[0].Agent!.Model);
        Assert.Contains("profile.schema.json", UserPackVersion.FromSnapshot(compiled.Snapshot!)!.Schemas.Keys);
    }
}
