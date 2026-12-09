using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.UnitTests.Consumer;

/// <summary>FR-491 (1.0.0, M103): what an app discovers about a workflow version.</summary>
public class WorkflowDescriptionTests
{
    private const string Pipeline = """
        pipeline: lookup
        version: 1
        title: Lookup
        trigger: { kind: manual }
        approval_modes: [strict, advisory]
        default_approval_mode: advisory
        start: [draft]
        artifacts:
          brief: { title: Brief, format: json, schema: brief.schema.json, approval: auto_lock, cascade: downstream, input: true }
          draft: { title: Draft, format: markdown, approval: auto_lock, cascade: downstream }
        statuses:
          drafting:  { generic: active }
          approving: { generic: active }
          done:      { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: drafting
            agent: { key: drafter, prompt: lookup.draft }
            inputs: [brief]
            output: draft
          - id: approve
            title: Approve
            status: approving
            gate: { type: publish_approval, modes: [strict, advisory] }
        """;

    private static PipelineDefinition Definition()
    {
        var parsed = PipelineDefinitionLoader.Parse(Pipeline);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    private static readonly Dictionary<string, string> Schemas = new() { ["brief.schema.json"] = """{"type":"object"}""" };

    [Fact]
    public void FR491_a_user_packs_pipeline_is_described_with_its_public_id_triggers_modes_inputs_gates_and_outputs()
    {
        var description = WorkflowDescriptions.Build("acme", official: false, [Definition()], Schemas, [], [], []);

        Assert.Equal("pack:acme", description.Scope);
        var pipeline = Assert.Single(description.Pipelines);
        Assert.Equal(("acme.lookup", "lookup", "Lookup"), (pipeline.Id, pipeline.Key, pipeline.Title));
        Assert.Equal([TriggerKind.Manual], pipeline.Triggers);
        Assert.Equal([ApprovalMode.Strict, ApprovalMode.Advisory], pipeline.ApprovalModes);
        Assert.Equal(ApprovalMode.Advisory, pipeline.DefaultApprovalMode);
        Assert.Equal(new ListingInput("brief", "Brief", ArtifactFormat.Json, """{"type":"object"}"""), Assert.Single(pipeline.Inputs));
        Assert.Equal("approve", Assert.Single(pipeline.Gates).Stage);
        Assert.Equal(new WorkflowOutput("draft", "Draft", ArtifactFormat.Markdown), Assert.Single(pipeline.Outputs));
    }

    [Fact]
    public void FR491_an_official_packs_pipeline_keeps_its_registered_id() =>
        Assert.Equal("lookup", Assert.Single(WorkflowDescriptions.Build("acme", official: true, [Definition()], Schemas, [], [], []).Pipelines).Id);

    [Fact]
    public void FR491_only_secrets_the_app_may_or_must_provide_are_listed()
    {
        var tool = new UserPackTool(
            "search", "Search", "Searches", "{}", "GET", "https://api.acme.test/search",
            new Dictionary<string, string>
            {
                ["A"] = "{{secret.MINE}}",
                ["B"] = "{{secret.EITHER}}",
                ["C"] = "{{secret.YOURS}}",
            },
            ToolTier.Read);
        UserPackSecret[] secrets =
        [
            new("MINE", "Publisher's", UserPackSecretProvider.Publisher),
            new("EITHER", "Either", UserPackSecretProvider.Either),
            new("YOURS", "Consumer's", UserPackSecretProvider.Consumer),
        ];

        var description = WorkflowDescriptions.Build("acme", official: false, [Definition()], Schemas, [tool], [], secrets);

        Assert.Equal(["EITHER", "YOURS"], description.ConsumerSecrets.Select(s => s.Name).Order(StringComparer.Ordinal));
        Assert.All(description.ConsumerSecrets, s => Assert.Equal(["api.acme.test"], s.Hosts));
    }
}
