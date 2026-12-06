using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Packs.CanvasFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-459, §4.106 (1.0.0): which YAML the canvas can express, the round trip, and import and export.</summary>
public sealed class CanvasExpressibilityTests
{
    private static readonly string GoldenYaml = Fixtures.Read("canvas-review.pipeline.yaml");

    private static string WithRoutes => GoldenYaml.Replace(
        "    on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }\n",
        "    on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }\n    routes: [draft]\n",
        StringComparison.Ordinal);

    [Fact]
    public void FR459_4_106_the_golden_definition_round_trips_through_its_canvas_layout()
    {
        var definition = UserPackCompiler.ParseYaml(Content, GoldenYaml)!;

        var document = CanvasExpressibility.ToCanvas(definition, Content, Title);

        Assert.NotNull(document);
        Assert.Empty(CanvasExpressibility.Blockers(definition));
        Assert.Equal(["draft", "review", "done"], document.Nodes.Select(n => n.Id));
        Assert.Equal(["draft->review:success", "review->done:success", "review->draft:reject"], document.Edges.Select(e => e.Id));
        var reread = CanvasDocumentReader.Read(CanvasDocumentWriter.Write(document));
        Assert.Empty(reread.Diagnostics);
        Assert.Equal(DefinitionHash.Compute(definition), DefinitionHash.Compute(CanvasCompiler.Compile(reread.Document!, Content, PipelineKey, Title).Definition!));
    }

    [Fact]
    public void FR459_a_yaml_pipeline_using_routes_stays_in_yaml_mode_and_its_graph_renders()
    {
        Assert.Contains("routes:", WithRoutes, StringComparison.Ordinal);
        var definition = UserPackCompiler.ParseYaml(Content, WithRoutes)!;

        var imported = PackImportPlanner.Pipeline(Content, PipelineKey, Title, WithRoutes);
        var graph = DefinitionGraph.From(definition);

        Assert.Contains("routes", CanvasExpressibility.Blockers(definition));
        Assert.Equal((UserPackPipelineMode.Yaml, WithRoutes, (string?)null), (imported.Mode, imported.Yaml, imported.Canvas));
        Assert.Contains(graph.Edges, e => e.Kind == GraphEdgeKind.Route);
    }

    [Theory]
    [InlineData("followups")]
    [InlineData("outcomes")]
    [InlineData("loop")]
    [InlineData("feedback")]
    [InlineData("from_runs")]
    public void FR459_4_105_the_yaml_only_constructs_are_blockers(string construct)
    {
        var definition = UserPackCompiler.ParseYaml(Content, GoldenYaml)!;
        var stage = definition.Stages[0];
        var changed = construct switch
        {
            "followups" => definition with { FollowUps = [new FollowUpDefinition("draft", ["1d"])] },
            "outcomes" => definition with { Outcomes = [new OutcomeDefinition("score", "Score", null, "draft")] },
            "loop" => definition with { Stages = [stage with { Loop = new LoopDefinition("draft", null, IterationCap.Fixed(2), []) }, definition.Stages[1]] },
            "feedback" => definition with { Stages = [stage with { Feedback = new FeedbackInjectionDefinition(true, 10) }, definition.Stages[1]] },
            _ => definition with { Stages = [stage with { FromRuns = [new RunsInputDefinition("other", "brief", "7d")] }, definition.Stages[1]] },
        };

        Assert.Contains(construct, CanvasExpressibility.Blockers(changed));
        Assert.Null(CanvasExpressibility.ToCanvas(changed, Content, Title));
    }

    [Fact]
    public void FR459_an_imported_yaml_the_canvas_expresses_opens_in_canvas_mode_with_the_same_definition()
    {
        var imported = PackImportPlanner.Pipeline(Content, PipelineKey, Title, GoldenYaml);
        var fromYaml = UserPackCompiler.Compile(Content with { Pipelines = [Pipeline() with { Mode = UserPackPipelineMode.Yaml, Canvas = null, Yaml = GoldenYaml }] }, null, UserPackFixture.Official, TestContext.Current.CancellationToken);
        var fromCanvas = UserPackCompiler.Compile(Content with { Pipelines = [imported] }, null, UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.Equal((UserPackPipelineMode.Canvas, (string?)null), (imported.Mode, imported.Yaml));
        Assert.Null(StoredJson.Problem(imported.Canvas!));
        Assert.True(fromCanvas.IsValid, string.Join("; ", fromCanvas.Diagnostics));
        Assert.Equal(fromYaml.Snapshot!.ContentHash, fromCanvas.Snapshot!.ContentHash);
    }

    [Fact]
    public void FR459_a_title_that_differs_from_the_yamls_keeps_yaml_mode()
    {
        Assert.Equal(UserPackPipelineMode.Yaml, PackImportPlanner.Pipeline(Content, PipelineKey, "Another title", GoldenYaml).Mode);
        Assert.Equal(UserPackPipelineMode.Yaml, PackImportPlanner.Pipeline(UserPackFixture.Content, "triage", "Triage", UserPackFixture.PipelineYaml).Mode);
    }

    [Fact]
    public void FR459_FR462_a_canvas_pipeline_exports_its_compiled_definition_and_imports_back_to_the_same_snapshot()
    {
        var files = PackExport.Files("Pack", Content);
        var exported = files.Single(f => f.Path == $"pipelines/{PipelineKey}.pipeline.yaml").Text;

        var imported = PackImportPlanner.Pipeline(Content with { Pipelines = [] }, PipelineKey, Title, exported);
        var before = UserPackCompiler.Compile(Content, null, UserPackFixture.Official, TestContext.Current.CancellationToken);
        var after = UserPackCompiler.Compile(Content with { Pipelines = [imported] }, null, UserPackFixture.Official, TestContext.Current.CancellationToken);

        Assert.Equal(UserPackPipelineMode.Canvas, imported.Mode);
        Assert.Equal(before.Snapshot!.ContentHash, after.Snapshot!.ContentHash);
    }

    [Fact]
    public void FR459_FR462_a_canvas_that_doesnt_compile_exports_its_document_and_imports_back_in_canvas_mode()
    {
        var rough = new UserPackPipeline("rough", "Rough draft", UserPackPipelineMode.Canvas,
            """{ "nodes": [{ "id": "solo", "type": "agent", "data": { "agent": "ghost" } }], "edges": [] }""", null);
        var content = Content with { Pipelines = [Pipeline(), rough] };

        var files = PackExport.Files("Pack", content);
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, PackImportReader.Read(PackArchive.ReadZip("pack.zip", PackExport.Write("Pack", content))), TestContext.Current.CancellationToken);

        Assert.Equal(rough.Canvas, files.Single(f => f.Path == "pipelines/rough.canvas.json").Text);
        Assert.DoesNotContain(files, f => f.Path == "pipelines/rough.pipeline.yaml");
        Assert.True(plan.IsValid, string.Join("; ", plan.Problems.Select(p => p.Message)));
        Assert.Equal(rough, plan.Merged.Pipelines.Single(p => p.Key == "rough"));
        Assert.Equal(
            UserPackCompiler.Compile(content, null, UserPackFixture.Official, TestContext.Current.CancellationToken).Snapshot!.ContentHash,
            UserPackCompiler.Compile(plan.Merged, null, UserPackFixture.Official, TestContext.Current.CancellationToken).Snapshot!.ContentHash);
    }

    [Fact]
    public void FR462_a_pipeline_with_both_a_yaml_and_a_canvas_file_is_in_the_upload_twice()
    {
        var import = PackImportReader.Read(PackArchive.ReadZip("pack.zip", Zip(
            ($"pipelines/{PipelineKey}.pipeline.yaml", GoldenYaml), ($"pipelines/{PipelineKey}.canvas.json", Document))));
        var broken = PackImportReader.Read(PackArchive.ReadZip("pack.zip", Zip(("pipelines/rough.canvas.json", "[1]"))));

        Assert.Contains(import.Problems, p => p.Message.Contains("twice", StringComparison.Ordinal));
        Assert.Contains(broken.Problems, p => p.Path == "pipelines/rough.canvas.json");
    }

    private static byte[] Zip(params (string Path, string Text)[] files)
    {
        using var buffer = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in files)
            {
                using var stream = archive.CreateEntry(path).Open();
                stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            }
        }

        return buffer.ToArray();
    }
}
