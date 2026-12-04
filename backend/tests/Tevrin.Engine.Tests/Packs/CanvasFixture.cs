using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// §4.106's example canvas document (draft → review gate → done, with review's reject edge back to draft) over a small
/// pack: agents writer and editor, templates brief (an input) and post_draft (<see cref="Content"/>, which compiles to
/// the golden file exactly). <see cref="WithTool"/> adds the tool lookup (called by the writer, with the secret TOKEN).
/// Tests edit the document's JSON one value at a time.
/// </summary>
public static class CanvasFixture
{
    public const string PipelineKey = "canvas-review";

    public const string Title = "Canvas review";

    public const string Document = """
        {
          "nodes": [
            { "id": "draft", "type": "agent", "position": { "x": 0, "y": 0 },
              "data": { "agent": "writer", "inputs": ["brief"], "output": "post_draft", "validators": ["editor"],
                        "onInvalid": { "retry": 3, "then": "escalate" } } },
            { "id": "review", "type": "gate", "position": { "x": 240, "y": 0 },
              "data": { "gateType": "post_approval", "approves": "post_draft", "modes": ["strict"] } },
            { "id": "done", "type": "end", "position": { "x": 480, "y": 0 }, "data": { "status": "completed" } }
          ],
          "edges": [
            { "id": "e1", "source": "draft", "target": "review", "kind": "success" },
            { "id": "e2", "source": "review", "target": "done" },
            { "id": "e3", "source": "review", "target": "draft", "kind": "reject" }
          ]
        }
        """;

    public static UserPackArtifactTemplate PostDraft { get; } = new(
        "post_draft", "Post draft", UserPackArtifactFormat.Markdown, null, "# Post\n", ArtifactApproval.Required, CascadeMode.Downstream, false, ArtifactScope.Run);

    public static UserPackPipeline Pipeline(string document = Document) => new(PipelineKey, Title, UserPackPipelineMode.Canvas, document, null);

    public static UserPackContent Content { get; } = new()
    {
        Agents = [UserPackFixture.Writer with { Tools = [] }, UserPackFixture.Editor],
        Artifacts = [UserPackFixture.Brief, PostDraft],
        Pipelines = [Pipeline()],
    };

    /// <summary><see cref="Content"/> with the writer calling the tool lookup, whose header names the secret TOKEN.</summary>
    public static UserPackContent WithTool { get; } = Content with
    {
        Agents = [UserPackFixture.Writer, UserPackFixture.Editor],
        Tools = [UserPackFixture.Lookup],
        SecretNames = ["TOKEN"],
    };

    public static CanvasCompilation Compile(string document = Document, UserPackContent? content = null) =>
        CanvasCompiler.Compile(document, content ?? Content, PipelineKey, Title);

    /// <summary><see cref="Document"/> changed by <paramref name="edit"/>.</summary>
    public static string Edited(Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(Document)!.AsObject();
        edit(root);
        return root.ToJsonString();
    }

    public static JsonArray Nodes(JsonObject root) => root["nodes"]!.AsArray();

    public static JsonArray Edges(JsonObject root) => root["edges"]!.AsArray();

    public static JsonObject Node(JsonObject root, string id) => Nodes(root).Single(n => (string)n!["id"]! == id)!.AsObject();

    public static void RemoveEdge(JsonObject root, string id) => Edges(root).Remove(Edges(root).Single(e => (string)e!["id"]! == id));

    public static void AddEdge(JsonObject root, string id, string source, string target, string kind = "success") =>
        Edges(root).Add(new JsonObject { ["id"] = id, ["source"] = source, ["target"] = target, ["kind"] = kind });

    /// <summary>The diagnostics as (code, node, edge).</summary>
    public static List<(string Code, string? Node, string? Edge)> Codes(CanvasCompilation compiled) =>
        [.. compiled.Diagnostics.Select(d => (d.Code, d.NodeId, d.EdgeId))];
}
