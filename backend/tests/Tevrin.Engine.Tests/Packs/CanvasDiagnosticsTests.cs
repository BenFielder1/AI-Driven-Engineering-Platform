using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Engine.Tests.Packs.CanvasFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-460, §4.106 (1.0.0): every canvas diagnostic, each from one change to the example document.</summary>
public sealed class CanvasDiagnosticsTests
{
    private static JsonObject AgentNode(string id, string? agent = "writer") =>
        new() { ["id"] = id, ["type"] = "agent", ["data"] = new JsonObject { ["agent"] = agent } };

    [Fact]
    public void FR460_CANVAS_START_when_no_node_lacks_an_incoming_success_edge()
    {
        var compiled = Compile(Edited(root =>
        {
            RemoveEdge(root, "e3");
            AddEdge(root, "back", "review", "draft");
            RemoveEdge(root, "e2");
        }));

        Assert.Contains((CanvasCodes.Start, null, null), Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_START_at_each_start_when_there_are_two()
    {
        var compiled = Compile(Edited(root =>
        {
            Nodes(root).Add(AgentNode("extra"));
            AddEdge(root, "e4", "extra", "review");
        }));

        Assert.Equal([(CanvasCodes.Start, "draft", null), (CanvasCodes.Start, "extra", null)], Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_START_when_the_canvas_has_only_ends()
    {
        var compiled = Compile("""{ "nodes": [{ "id": "done", "type": "end", "data": { "status": "completed" } }], "edges": [] }""");

        Assert.Equal([(CanvasCodes.Start, null, null)], Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_CYCLE_and_CANVAS_UNREACHABLE_for_a_loop_of_success_edges_the_start_never_reaches()
    {
        var compiled = Compile(Edited(root =>
        {
            Nodes(root).Add(AgentNode("ping"));
            Nodes(root).Add(AgentNode("pong"));
            AddEdge(root, "e4", "ping", "pong");
            AddEdge(root, "e5", "pong", "ping");
        }));

        Assert.Equal(
            [(CanvasCodes.Cycle, "ping", null), (CanvasCodes.Unreachable, "ping", null), (CanvasCodes.Unreachable, "pong", null)],
            Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_CYCLE_for_a_node_connected_to_itself()
    {
        var compiled = Compile(Edited(root => AddEdge(root, "e4", "draft", "draft")));

        Assert.Contains((CanvasCodes.Cycle, null, "e4"), Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_DEAD_END_for_a_node_with_no_success_edge()
    {
        var compiled = Compile(Edited(root => RemoveEdge(root, "e1")));

        Assert.Contains((CanvasCodes.DeadEnd, "draft", null), Codes(compiled));
    }

    [Theory]
    [InlineData("draft", "ghost", "success")]
    [InlineData("draft", "done", "reject")]
    [InlineData("review", "done", "reject")]
    [InlineData("draft", "done", "success")]
    [InlineData("draft", "draft", "veto")]
    [InlineData("review", "draft", "reject")]
    public void FR460_CANVAS_EDGE_for_an_edge_that_cant_be(string source, string target, string kind)
    {
        // Unknown target; reject not from a gate; reject to an end; a second success out of draft; veto from an agent with
        // no veto agents; a second reject out of review.
        var compiled = Compile(Edited(root => AddEdge(root, "bad", source, target, kind)));

        Assert.Contains((CanvasCodes.Edge, null, "bad"), Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_EDGE_for_a_reject_edge_to_a_node_that_isnt_upstream()
    {
        var compiled = Compile(Edited(root =>
        {
            Nodes(root).Add(new JsonObject
            {
                ["id"] = "publish",
                ["type"] = "agent",
                ["data"] = new JsonObject { ["agent"] = "writer", ["inputs"] = new JsonArray("post_draft") },
            });
            Edges(root).Single(e => (string)e!["id"]! == "e2")!["target"] = "publish";
            AddEdge(root, "e4", "publish", "done");
            Edges(root).Single(e => (string)e!["id"]! == "e3")!["target"] = "publish";
        }));

        Assert.Equal([(CanvasCodes.Edge, null, "e3")], Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_EDGE_for_a_success_edge_into_the_failed_end()
    {
        var compiled = Compile(Edited(root =>
        {
            Nodes(root).Add(new JsonObject { ["id"] = "failed", ["type"] = "end", ["data"] = new JsonObject { ["status"] = "failed" } });
            Edges(root).Single(e => (string)e!["id"]! == "e2")!["target"] = "failed";
        }));

        Assert.Contains((CanvasCodes.Edge, null, "e2"), Codes(compiled));
    }

    [Fact]
    public void FR460_CANVAS_INPUT_for_an_input_no_upstream_node_produces()
    {
        var compiled = Compile(Edited(root => Node(root, "draft")["data"]!["inputs"] = new JsonArray("brief", "post_draft")));

        var diagnostic = Assert.Single(compiled.Diagnostics);
        Assert.Equal((CanvasCodes.Input, "draft", "nodes[0].data.inputs[1]"), (diagnostic.Code, diagnostic.NodeId, diagnostic.Path));
    }

    [Fact]
    public void FR460_a_project_scope_artefact_is_an_input_no_node_needs_to_produce()
    {
        var content = Content with { Artifacts = [UserPackFixture.Brief with { Input = false, Scope = ArtifactScope.Project }, PostDraft] };

        Assert.DoesNotContain(Compile(content: content).Diagnostics, d => d.Code == CanvasCodes.Input);
    }

    [Fact]
    public void FR458_FR460_CANVAS_FLOW_for_a_flow_node_missing_its_branch_output()
    {
        var content = Content with
        {
            Agents = [.. Content.Agents, UserPackFixture.Editor with { Key = "critic", Title = "Critic" }],
            Flows = [new UserPackFlow("panel", "Panel", UserPackFlowKind.Ensemble, """{"agents":["writer","editor"],"aggregator":"critic"}""")],
        };
        var document = Edited(root =>
        {
            Node(root, "draft")["type"] = "flow";
            Node(root, "draft")["data"] = new JsonObject { ["flow"] = "panel", ["inputs"] = new JsonArray("brief"), ["output"] = "post_draft" };
        });

        var diagnostic = Assert.Single(Compile(document, content).Diagnostics);

        Assert.Equal((CanvasCodes.Flow, "draft", "nodes[0].data.branchOutput"), (diagnostic.Code, diagnostic.NodeId, diagnostic.Path));
    }

    [Fact]
    public void FR460_FR465_a_node_naming_something_the_pack_lacks_is_DEF_USER_PACK_REFERENCE()
    {
        var compiled = Compile(Edited(root =>
        {
            Node(root, "draft")["data"]!["agent"] = "ghost";
            Node(root, "review")["data"]!["approves"] = "nothing";
        }));

        Assert.Equal(
            [("draft", "nodes[0].data.agent"), ("review", "nodes[1].data.approves")],
            compiled.Diagnostics.Where(d => d.Code == DefinitionErrorCodes.UserPackReference).Select(d => (d.NodeId!, d.Path)));
    }

    [Fact]
    public void FR460_bad_ids_repeated_ids_missing_settings_and_bad_json_are_DEF_PARSE_or_DEF_DUPLICATE_ID()
    {
        var compiled = Compile(Edited(root =>
        {
            Node(root, "review")["data"]!.AsObject().Remove("gateType");
            Nodes(root).Add(AgentNode("Bad-Id"));
            Nodes(root).Add(new JsonObject { ["id"] = "done", ["type"] = "end", ["data"] = new JsonObject { ["status"] = "completed" } });
        }));

        Assert.Contains(compiled.Diagnostics, d => d is { Code: DefinitionErrorCodes.Parse, NodeId: "review", Path: "nodes[1].data.gateType" });
        Assert.Contains(compiled.Diagnostics, d => d is { Code: DefinitionErrorCodes.Parse, NodeId: "Bad-Id", Path: "nodes[3].id" });
        Assert.Contains(compiled.Diagnostics, d => d is { Code: DefinitionErrorCodes.DuplicateId, NodeId: "done" });
        Assert.Equal(DefinitionErrorCodes.Parse, Assert.Single(Compile("not json").Diagnostics).Code);
        Assert.Equal("nodes[0].type", Assert.Single(Compile("""{ "nodes": [{ "id": "a1", "type": "robot" }] }""").Diagnostics).Path);
    }

    [Fact]
    public void FR460_a_second_completed_end_is_DEF_PARSE()
    {
        var compiled = Compile(Edited(root =>
            Nodes(root).Add(new JsonObject { ["id"] = "finished", ["type"] = "end", ["data"] = new JsonObject { ["status"] = "completed" } })));

        Assert.Equal([(DefinitionErrorCodes.Parse, "finished", null)], Codes(compiled));
    }

    [Fact]
    public void FR460_compiling_is_deterministic()
    {
        var first = Compile();
        var second = Compile();

        Assert.Equal(DefinitionHash.CanonicalJson(first.Definition!), DefinitionHash.CanonicalJson(second.Definition!));
        Assert.Equal(CanvasCodes.All.Count, CanvasCodes.All.Distinct().Count());
    }
}
