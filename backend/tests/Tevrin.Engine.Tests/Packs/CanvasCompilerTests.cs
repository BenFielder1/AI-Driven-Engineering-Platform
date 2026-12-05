using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Packs.CanvasFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-459, FR-460, §4.106 (1.0.0): compiling a canvas document, against the golden file.</summary>
public sealed class CanvasCompilerTests
{
    private const string Golden = "canvas-review.pipeline.yaml";

    [Fact]
    public void FR460_4_106_the_example_compiles_to_the_golden_file_with_no_diagnostics()
    {
        var compiled = Compile();

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics));
        Assert.Equal(DefinitionHash.CanonicalJson(Fixtures.Load(Golden)), DefinitionHash.CanonicalJson(compiled.Definition!));
    }

    [Fact]
    public void FR460_the_example_passes_the_definition_validator_and_the_user_pack_rules()
    {
        var (definition, diagnostics) = UserPackCompiler.CompilePipeline(Content, Pipeline(), null, UserPackFixture.Official);
        var pack = UserPackCompiler.Compile(Content, null, UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        Assert.NotNull(definition);
        Assert.True(pack.IsValid, string.Join("; ", pack.Diagnostics));
        Assert.Equal(DefinitionHash.Compute(Fixtures.Load(Golden)), DefinitionHash.Compute(pack.Definitions[PipelineKey]));
    }

    [Fact]
    public void FR460_4_106_the_example_compiles_as_described()
    {
        var definition = Compile().Definition!;

        Assert.Equal(["draft"], definition.Start);
        var draft = definition.Stages[0];
        Assert.Equal(("writer", "writer", "agent.run"), (draft.Agent!.Key, draft.Agent.Prompt, draft.Agent.JobType));
        Assert.Empty(draft.Agent.Tools);
        Assert.Equal(("editor", "user-agent.draft.editor"), (Assert.Single(draft.Agents).Key, draft.Agents[0].JobType));
        Assert.Equal("editor", Assert.Single(draft.Validate).Agent);
        Assert.Equal(new OnInvalidPolicy(true, 3, InvalidOutcome.Escalate), draft.OnInvalid);
        var review = definition.Stages[1];
        Assert.Equal(("post_approval", "post_draft"), (review.Gate!.Type, review.Gate.Approves));
        Assert.Equal([ApprovalMode.Strict], review.Gate.Modes);
        Assert.Equal(new RejectTransition("draft", IterationCap.Fixed(3)), review.OnReject);
        Assert.Equal([("draft", GenericRunStatus.Active), ("review", GenericRunStatus.Active), ("done", GenericRunStatus.Completed)],
            definition.Statuses.Select(s => (s.Name, s.Generic)));
        Assert.Equal([TriggerKind.Manual, TriggerKind.Webhook, TriggerKind.Schedule], definition.DeclaredTriggers.Select(t => t.Kind));
        Assert.Equal(new Dictionary<string, string> { ["draft"] = "draft", ["review"] = "review" }, Compile().StageNodes);
    }

    [Fact]
    public void FR460_4_104_moving_a_node_doesnt_change_the_definition()
    {
        var moved = Edited(root => Node(root, "review")["position"] = new JsonObject { ["x"] = 900, ["y"] = 320 });

        Assert.Equal(DefinitionHash.Compute(Compile().Definition!), DefinitionHash.Compute(Compile(moved).Definition!));
    }

    [Fact]
    public void FR460_4_106_removing_the_edge_from_review_gives_one_diagnostic_naming_review()
    {
        var compiled = Compile(Edited(root => RemoveEdge(root, "e2")));

        var diagnostic = Assert.Single(compiled.Diagnostics);
        Assert.Equal((CanvasCodes.DeadEnd, "review"), (diagnostic.Code, diagnostic.NodeId));
        Assert.Null(compiled.Definition);
    }

    [Fact]
    public void FR460_4_106_a_success_edge_out_of_an_end_is_CANVAS_EDGE()
    {
        var compiled = Compile(Edited(root => AddEdge(root, "e4", "done", "draft")));

        Assert.Equal([(CanvasCodes.Edge, null, "e4")], Codes(compiled));
    }

    [Fact]
    public void FR460_a_link_to_the_canvas_node_is_given_for_definition_errors()
    {
        var bad = Edited(root => Node(root, "review")["data"]!["description"] = new string('x', 501));
        var (_, diagnostics) = UserPackCompiler.CompilePipeline(Content, Pipeline(bad), null, UserPackFixture.Official);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((DefinitionErrorCodes.Parse, "review", "stages[1].gate.description"), (diagnostic.Code, diagnostic.NodeId, diagnostic.Path));
    }

    [Fact]
    public void FR460_tools_come_from_the_agent_component_and_the_tool_policy_applies_to_its_bindings()
    {
        var read = Edited(root => Node(root, "draft")["data"]!["toolPolicy"] = "read");

        var draft = Compile(read, WithTool).Definition!.Stages[0];

        Assert.Equal(ToolTier.Read, draft.ToolPolicy!.MaxTier);
        Assert.Equal(ToolTier.Read, draft.Agents[0].ToolPolicy!.MaxTier);
        Assert.Equal(UserPackFixture.Writer.Tools, draft.Agent!.Tools);
    }

    [Fact]
    public void FR460_a_veto_edge_to_an_earlier_node_is_on_veto_to_and_to_the_end_is_end_vetoed()
    {
        var toDraft = Edited(root =>
        {
            Node(root, "review")["type"] = "agent";
            Node(root, "review")["data"] = new JsonObject { ["agent"] = "writer", ["veto"] = new JsonArray("editor"), ["inputs"] = new JsonArray("post_draft") };
            RemoveEdge(root, "e3");
            AddEdge(root, "v1", "review", "draft", "veto");
        });
        var toEnd = toDraft.Replace("\"target\":\"draft\",\"kind\":\"veto\"", "\"target\":\"done\",\"kind\":\"veto\"", StringComparison.Ordinal);

        var vetoTo = Compile(toDraft);
        var vetoEnd = Compile(toEnd);

        Assert.True(vetoTo.IsValid, string.Join("; ", vetoTo.Diagnostics));
        Assert.Equal("draft", vetoTo.Definition!.Stages[1].OnVeto!.To);
        Assert.Equal(OnVetoDefinition.EndVetoed, vetoEnd.Definition!.Stages[1].OnVeto);
        Assert.Equal("editor", Assert.Single(vetoEnd.Definition.Stages[1].Veto).Agent);
    }

    [Fact]
    public void FR460_a_failed_end_names_the_failed_status_and_needs_no_edge()
    {
        var failing = Edited(root =>
        {
            Node(root, "draft")["data"]!["onInvalid"] = new JsonObject { ["retry"] = 2, ["then"] = "fail" };
            Nodes(root).Add(new JsonObject { ["id"] = "gave_up", ["type"] = "end", ["data"] = new JsonObject { ["status"] = "failed" } });
        });

        var compiled = Compile(failing);

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics));
        Assert.Contains(new StatusDefinition("gave_up", GenericRunStatus.Failed), compiled.Definition!.Statuses);
        Assert.Equal(InvalidOutcome.Fail, compiled.Definition.Stages[0].OnInvalid!.Then);
    }

    [Fact]
    public void FR460_without_an_input_artefact_there_is_no_webhook_and_without_gates_the_mode_is_strict()
    {
        var plain = Edited(root =>
        {
            Node(root, "draft")["data"]!.AsObject().Remove("inputs");
            Nodes(root).Remove(Node(root, "review"));
            RemoveEdge(root, "e2");
            RemoveEdge(root, "e3");
            Edges(root)[0]!["target"] = "done";
        });

        var definition = Compile(plain).Definition!;

        Assert.Equal([TriggerKind.Manual, TriggerKind.Schedule], definition.DeclaredTriggers.Select(t => t.Kind));
        Assert.Empty(definition.DeclaredTriggers[1].Options);
        Assert.Equal([ApprovalMode.Strict], definition.ApprovalModes);
        Assert.Equal(["post_draft"], definition.Artifacts.Select(a => a.Key));
    }

    [Fact]
    public void FR458_FR460_an_ensemble_flow_node_compiles_to_a_fan_out_then_an_aggregating_agent()
    {
        var critic = UserPackFixture.Editor with { Key = "critic", Title = "Critic", Model = null };
        var content = Content with
        {
            Agents = [.. Content.Agents, critic, UserPackFixture.Editor with { Key = "judge", Title = "Judge" }],
            Artifacts = [.. Content.Artifacts, PostDraft with { Key = "opinion", Title = "Opinion" }],
            Flows = [new UserPackFlow("panel", "Panel", UserPackFlowKind.Ensemble, """{"agents":["writer","editor","critic"],"aggregator":"judge"}""")],
        };
        var document = Edited(root =>
        {
            Node(root, "draft")["type"] = "flow";
            Node(root, "draft")["data"] = new JsonObject
            {
                ["flow"] = "panel",
                ["inputs"] = new JsonArray("brief"),
                ["output"] = "post_draft",
                ["branchOutput"] = "opinion",
            };
        });

        var compiled = Compile(document, content);

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics));
        var stages = compiled.Definition!.Stages;
        Assert.Equal(["writer", "editor", "critic"], stages[0].FanOut!.Agents);
        Assert.Equal(("draft_aggregate", "draft", "judge"), (stages[1].Id, stages[1].Aggregate!.From, stages[1].Agent!.Key));
        Assert.Equal("draft", compiled.Definition.Stages[2].OnReject!.To);
        Assert.Equal("draft", compiled.StageNodes["draft_aggregate"]);
        Assert.Equal(["draft", "draft_aggregate", "review", "done"], compiled.Definition.Statuses.Select(s => s.Name));
    }

    [Fact]
    public void FR460_a_map_flow_writes_its_max_items_within_the_user_pack_limit()
    {
        var content = Content with
        {
            Artifacts = [.. Content.Artifacts, PostDraft with { Key = "items", Title = "Items", Format = UserPackArtifactFormat.Json, Skeleton = null, Input = true }],
            Flows = [new UserPackFlow("each", "Each", UserPackFlowKind.Map, """{"agent":"writer","over":"list"}""")],
        };
        var document = Edited(root =>
        {
            Node(root, "draft")["type"] = "flow";
            Node(root, "draft")["data"] = new JsonObject { ["flow"] = "each", ["inputs"] = new JsonArray("items"), ["output"] = "post_draft" };
        });

        var map = Compile(document, content).Definition!.Stages[0].Map!;

        Assert.Equal((UserPackDefinitionRules.MaxMapItems, "items.list"), (map.MaxItems, map.Over));
    }

    [Fact]
    public void FR459_a_canvas_pipeline_runs_like_a_yaml_one_and_its_usage_counts()
    {
        var compiled = UserPackCompiler.Compile(WithTool, null, UserPackFixture.Official, TestContext.Current.CancellationToken);
        var users = UserPackUsage.UsersOf(WithTool);

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics));
        Assert.Equal([PipelineKey], users.PipelinesOf(PackComponentKind.Agent, "editor"));
        Assert.Equal([PipelineKey], users.PipelinesOf(PackComponentKind.Tool, "lookup"));
        Assert.Equal([PipelineKey], users.PipelinesOf(PackComponentKind.ArtifactTemplate, "brief"));
    }
}
