using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// A small user pack (agents <c>writer</c> and <c>editor</c>, templates <c>brief</c> and <c>post_draft</c>, tool
/// <c>lookup</c>) and a valid pipeline <c>triage</c> over it (the §4.106 example's shape) that tests edit one line at a
/// time.
/// </summary>
public static class UserPackFixture
{
    public const string PipelineYaml = """
        pipeline: triage
        version: 1
        title: Triage
        triggers: [{ kind: manual }]
        approval_modes: [strict]
        default_approval_mode: strict
        start: [draft]
        artifacts:
          brief: { title: Brief, format: markdown, approval: auto_lock, cascade: downstream, input: true }
          post_draft: { title: Post draft, format: json, approval: required, cascade: downstream }
        statuses:
          draft: { generic: active }
          review: { generic: active }
          done: { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: draft
            agent: { key: writer, prompt: writer, tools: [lookup] }
            inputs: [brief]
            output: post_draft
            agents:
              - { key: editor, job_type: triage.editor, inputs: [post_draft] }
            validate:
              - { agent: editor }
            on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }
          - id: review
            title: Review
            status: review
            gate: { type: post_approval, modes: [strict], approves: post_draft }
            on_reject: { to: draft, max_iterations: 3 }
          - id: done
            title: Done
            status: done

        """;

    public static UserPackAgent Writer { get; } = new("writer", "Writer", "Writes the post.", "Write a post from {{brief}}.", 1, null, ["lookup"]);

    public static UserPackAgent Editor { get; } = new("editor", "Editor", "Checks the post.", "Check {{post_draft}}.", 2, "gpt-x", []);

    public static UserPackArtifactTemplate Brief { get; } = new(
        "brief", "Brief", UserPackArtifactFormat.Markdown, null, "# Brief\n", ArtifactApproval.AutoLock, CascadeMode.Downstream, true, ArtifactScope.Run);

    public static UserPackArtifactTemplate PostDraft { get; } = new(
        "post_draft", "Post draft", UserPackArtifactFormat.Json, """{ "type": "object", "required": ["title"] }""", null,
        ArtifactApproval.Required, CascadeMode.Downstream, false, ArtifactScope.Run);

    public static UserPackTool Lookup { get; } = new(
        "lookup", "Lookup", "Looks up an order.", """{ "type": "object", "properties": { "id": { "type": "string" } } }""",
        "GET", "https://api.acme.test/orders/{id}",
        new Dictionary<string, string>(StringComparer.Ordinal) { ["Authorization"] = "Bearer {{secret.TOKEN}}", ["Accept"] = "application/json" },
        ToolTier.Read);

    public static UserPackPipeline Triage { get; } = new("triage", "Triage", UserPackPipelineMode.Yaml, null, PipelineYaml);

    public static UserPackContent Content { get; } = new()
    {
        Agents = [Writer, Editor],
        Artifacts = [Brief, PostDraft],
        Tools = [Lookup],
        Pipelines = [Triage],
        SecretNames = ["TOKEN"],
    };

    /// <summary>The official names: the careers guard and handler of the acceptance line, an official tool and pipeline.</summary>
    public static OfficialPackNames Official { get; } = new()
    {
        PipelineIds = ["job-application", "sdlc"],
        Guards = ["careers.cv-traceability"],
        Handlers = ["careers.render"],
        Tools = ["sdlc.read-file"],
    };

    public static UserPackScope Scope { get; } = UserPackScope.For(Content, "triage", null, Official);

    public static PipelineDefinition Parse(string yaml)
    {
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    public static IReadOnlyDictionary<string, PipelineDefinition> Definitions(string yaml = PipelineYaml) =>
        new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal) { ["triage"] = Parse(yaml) };

    /// <summary><see cref="PipelineYaml"/> (or <paramref name="yaml"/>) with <paramref name="find"/> replaced (which must occur).</summary>
    public static string Edit(string find, string replace, string yaml = PipelineYaml)
    {
        Assert.Contains(find, yaml, StringComparison.Ordinal);
        return yaml.Replace(find, replace, StringComparison.Ordinal);
    }

    /// <summary>The user-pack diagnostics of <paramref name="yaml"/> as (code, path).</summary>
    public static List<(string Code, string Path)> Diagnostics(string yaml, UserPackScope? scope = null) =>
        [.. UserPackDefinitionRules.Validate(Parse(yaml), scope ?? Scope).Select(e => (e.Code, e.Path))];
}
