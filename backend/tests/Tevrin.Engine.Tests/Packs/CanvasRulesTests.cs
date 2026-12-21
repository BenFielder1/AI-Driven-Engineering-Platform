using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// FR-513 (canvas part, D-1.0.0-57), FR-515, FR-516 (1.0.0 M95): the canvas holds rule references. A validator, veto or
/// requirement entry may be <c>{ "rule": key }</c> (a check rule), and the Compute and Data source nodes
/// (<c>type: compute | fetch</c>, <c>data.rule</c>) compile to <c>compute:</c> and <c>fetch:</c> stages. They round-trip
/// through the layout, give diagnostics on the node, and count as uses of the rule.
/// </summary>
public sealed class CanvasRulesTests
{
    private const string Key = "rules-canvas";

    private const string Title = "Rules canvas";

    /// <summary>A check rule on the stage output.</summary>
    private static readonly UserPackRule HasTitle = new("has-title", UserPackRuleType.Check, "Has a title",
        """{"inputs":{"post":"output"},"checks":[{"id":"T1","kind":"require","that":"post.title != null","message":"the post has no title"}]}""");

    /// <summary>A check rule on the brief (an artefact, so it may be a requirement).</summary>
    private static readonly UserPackRule BriefPresent = new("brief-present", UserPackRuleType.Check, "Brief present",
        """{"inputs":{"brief":{"artifact":"brief"}},"checks":[{"id":"B1","kind":"require","that":"brief != null","message":"there is no brief"}]}""");

    /// <summary>A computation over the post draft.</summary>
    private static readonly UserPackRule PostStats = new("post-stats", UserPackRuleType.Compute, "Post stats",
        """{"inputs":{"post":{"artifact":"post_draft"}},"output":{"format":"compact","value":[{"name":"titled","formula":"post.title != null"}]}}""");

    /// <summary>A data source keyed by the brief.</summary>
    private static readonly UserPackRule BriefFacts = new("brief-facts", UserPackRuleType.Fetch, "Brief facts",
        """{"inputs":{"brief":{"artifact":"brief"}},"base":"https://api.acme.test","requests":[{"name":"facts","path":"/facts"}]}""");

    private static UserPackArtifactTemplate JsonTemplate(string key) =>
        new(key, KeyWords.Humanise(key), UserPackArtifactFormat.Json, null, null, ArtifactApproval.AutoLock, CascadeMode.Downstream, false, ArtifactScope.Run);

    /// <summary>draft (writer; validators editor and has-title; veto has-title, to done; requires brief-present) → stats
    /// (compute post-stats, no inputs of its own) → facts (fetch brief-facts, inputs [brief]) → review (gate) → done.</summary>
    private const string Document = """
        {
          "nodes": [
            { "id": "draft", "type": "agent", "position": { "x": 0, "y": 0 },
              "data": { "agent": "writer", "inputs": ["brief"], "output": "post_draft",
                        "validators": ["editor", { "rule": "has-title", "note": "kept by the editor" }],
                        "veto": [{ "rule": "has-title" }], "requires": [{ "rule": "brief-present" }] } },
            { "id": "stats", "type": "compute", "position": { "x": 240, "y": 0 },
              "data": { "rule": "post-stats", "output": "post_stats" } },
            { "id": "facts", "type": "fetch", "position": { "x": 480, "y": 0 },
              "data": { "rule": "brief-facts", "inputs": ["brief"], "output": "brief_facts" } },
            { "id": "review", "type": "gate", "position": { "x": 720, "y": 0 },
              "data": { "gateType": "post_approval", "approves": "post_draft", "modes": ["strict"] } },
            { "id": "done", "type": "end", "position": { "x": 960, "y": 0 }, "data": { "status": "completed" } }
          ],
          "edges": [
            { "id": "e1", "source": "draft", "target": "stats" },
            { "id": "e2", "source": "stats", "target": "facts" },
            { "id": "e3", "source": "facts", "target": "review" },
            { "id": "e4", "source": "review", "target": "done" },
            { "id": "e5", "source": "review", "target": "draft", "kind": "reject" },
            { "id": "e6", "source": "draft", "target": "done", "kind": "veto" }
          ]
        }
        """;

    private static UserPackPipeline Pipeline(string document = Document) => new(Key, Title, UserPackPipelineMode.Canvas, document, null);

    private static UserPackContent Content(string document = Document) => CanvasFixture.Content with
    {
        Artifacts = [.. CanvasFixture.Content.Artifacts, JsonTemplate("post_stats"), JsonTemplate("brief_facts")],
        Rules = [HasTitle, BriefPresent, PostStats, BriefFacts],
        Pipelines = [Pipeline(document)],
    };

    private static CanvasCompilation Compile(string document = Document) => CanvasCompiler.Compile(document, Content(document), Key, Title);

    private static (PipelineDefinition? Definition, IReadOnlyList<UserPackDiagnostic> Diagnostics) Validate(string document = Document) =>
        UserPackCompiler.CompilePipeline(Content(document), Pipeline(document), null, UserPackFixture.Official);

    private static string Edited(Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(Document)!.AsObject();
        edit(root);
        return root.ToJsonString();
    }

    private static JsonObject Data(JsonObject root, string id) =>
        root["nodes"]!.AsArray().Single(n => (string)n!["id"]! == id)!["data"]!.AsObject();

    [Fact]
    public void FR513_FR515_FR516_rule_entries_and_compute_and_data_source_nodes_compile_and_pass_the_validator()
    {
        var (definition, diagnostics) = Validate();

        Assert.Empty(diagnostics);
        var draft = definition!.FindStage("draft")!;
        Assert.Equal([("editor", null), (null, "has-title")], draft.Validate.Select(v => (v.Agent, v.Rule)));
        Assert.Equal([(null, "has-title")], draft.Veto.Select(v => (v.Agent, v.Rule)));
        Assert.Equal(OnVetoDefinition.EndVetoed, draft.OnVeto);
        Assert.Equal([new RuleRequirement("brief-present")], draft.Requires);
        Assert.Equal("editor", Assert.Single(draft.Agents).Key); // a rule isn't bound as an agent
        var stats = definition.FindStage("stats")!;
        Assert.Equal(("compute:post-stats", "post_stats", null), (stats.Handler, stats.Output, stats.Agent));
        Assert.Equal(["post_draft"], stats.Inputs); // the artefacts the rule reads, as the node names none
        var facts = definition.FindStage("facts")!;
        Assert.Equal(("fetch:brief-facts", "brief_facts"), (facts.Handler, facts.Output));
        Assert.Equal(["brief"], facts.Inputs);
        Assert.Equal(["brief", "brief_facts", "post_draft", "post_stats"], definition.Artifacts.Select(a => a.Key));
        Assert.Equal(["draft", "stats", "facts", "review"], definition.Stages.Select(s => s.Id));
        Assert.Equal("stats", Compile().StageNodes["stats"]);
    }

    [Fact]
    public void FR513_FR515_FR516_the_canvas_round_trips_through_yaml_and_writes_rule_entries_as_rule_objects()
    {
        var definition = Compile().Definition!;

        var document = CanvasExpressibility.ToCanvas(definition, Content(), Title);

        Assert.Empty(CanvasExpressibility.Blockers(definition));
        Assert.NotNull(document);
        Assert.Equal(
            [CanvasNodeType.Agent, CanvasNodeType.Compute, CanvasNodeType.Fetch, CanvasNodeType.Gate, CanvasNodeType.End],
            document.Nodes.Select(n => n.Type));
        var json = JsonNode.Parse(CanvasDocumentWriter.Write(document))!.AsObject();
        Assert.Equal("""["editor",{"rule":"has-title"}]""", Data(json, "draft")["validators"]!.ToJsonString());
        Assert.Equal("""[{"rule":"brief-present"}]""", Data(json, "draft")["requires"]!.ToJsonString());
        Assert.Equal("compute", (string)json["nodes"]![1]!["type"]!);
        Assert.Equal(("post-stats", "fetch", "brief-facts"), ((string)Data(json, "stats")["rule"]!, (string)json["nodes"]![2]!["type"]!, (string)Data(json, "facts")["rule"]!));
        var reread = CanvasDocumentReader.Read(json.ToJsonString());
        Assert.Empty(reread.Diagnostics);
        Assert.Equal(DefinitionHash.CanonicalJson(definition),
            DefinitionHash.CanonicalJson(CanvasCompiler.Compile(reread.Document!, Content(), Key, Title).Definition!));
    }

    [Fact]
    public void FR513_FR515_FR516_a_yaml_pipeline_naming_rules_where_the_canvas_has_them_opens_in_canvas_mode()
    {
        const string Yaml = """
            pipeline: rules-canvas
            version: 1
            title: Rules canvas
            triggers:
              - { kind: manual }
              - { kind: webhook, input: brief }
              - { kind: schedule, input: brief }
            approval_modes: [strict]
            default_approval_mode: strict
            start: [draft]
            artifacts:
              brief:       { title: Brief, format: markdown, approval: auto_lock, cascade: downstream, input: true }
              post_draft:  { title: Post draft, format: markdown, approval: required, cascade: downstream }
              post_stats:  { title: Post stats, format: json, approval: auto_lock, cascade: downstream }
            statuses:
              draft: { generic: active }
              stats: { generic: active }
              done:  { generic: completed }
            stages:
              - id: draft
                title: Draft
                status: draft
                agent: { key: writer, prompt: writer }
                requires:
                  - { rule: brief-present }
                inputs: [brief]
                output: post_draft
                validate:
                  - { rule: has-title }
              - id: stats
                title: Stats
                status: stats
                compute: post-stats
                inputs: [post_draft]
                output: post_stats
            """;
        var content = Content() with { Pipelines = [] };
        var definition = UserPackCompiler.ParseYaml(content, Yaml)!;

        var imported = PackImportPlanner.Pipeline(content, Key, Title, Yaml);

        Assert.Empty(CanvasExpressibility.Blockers(definition));
        Assert.Equal(UserPackPipelineMode.Canvas, imported.Mode);
        var document = CanvasDocumentReader.Read(imported.Canvas).Document!;
        Assert.Equal([CanvasCheck.OfRule("has-title")], document.FindNode("draft")!.Data.Validators);
        Assert.Equal((CanvasNodeType.Compute, "post-stats"), (document.FindNode("stats")!.Type, document.FindNode("stats")!.Data.Rule));
        Assert.Equal(DefinitionHash.Compute(definition), DefinitionHash.Compute(CanvasCompiler.Compile(document, content, Key, Title).Definition!));
    }

    [Theory]
    [InlineData("handler")]
    [InlineData("guard requirement")]
    [InlineData("followup")]
    [InlineData("map")]
    public void FR513_FR515_rules_the_canvas_has_no_place_for_stay_yaml_only(string construct)
    {
        var definition = Compile().Definition!;
        var stats = definition.FindStage("stats")!;
        StageDefinition Replace(StageDefinition s) => s.Id == "stats" ? construct switch
        {
            "handler" => stats with { Handler = "careers.render" },
            "guard requirement" => stats with { Requires = [new GuardRequirement("careers.cv-traceability")] },
            "map" => stats with { Map = new MapDefinition("post_draft.items", null, "compute:post-stats") },
            _ => s,
        } : s;
        var changed = construct == "followup"
            ? definition with { FollowUps = [new FollowUpDefinition("stats", ["1d"])] }
            : definition with { Stages = [.. definition.Stages.Select(Replace)] };

        Assert.Contains(construct switch { "handler" => "handlers", "guard requirement" => "requires", "followup" => "followups", _ => "flow constructs" },
            CanvasExpressibility.Blockers(changed));
        Assert.Null(CanvasExpressibility.ToCanvas(changed, Content(), Title));
    }

    [Fact]
    public void FR513_FR515_a_rule_the_pack_lacks_is_DEF_USER_PACK_REFERENCE_and_one_of_the_wrong_type_DEF_RULE_INPUT_on_the_node()
    {
        var compiled = Compile(Edited(root =>
        {
            Data(root, "draft")["validators"] = new JsonArray("editor", new JsonObject { ["rule"] = "ghost" });
            Data(root, "draft")["veto"] = new JsonArray(new JsonObject { ["rule"] = "post-stats" });
            Data(root, "stats")["rule"] = "has-title";
            Data(root, "facts")["rule"] = "post-stats";
        }));

        Assert.Null(compiled.Definition);
        Assert.Equal(
            [
                (DefinitionErrorCodes.UserPackReference, "draft", "nodes[0].data.validators[1].rule"),
                (DefinitionErrorCodes.RuleInput, "draft", "nodes[0].data.veto[0].rule"),
                (DefinitionErrorCodes.RuleInput, "stats", "nodes[1].data.rule"),
                (DefinitionErrorCodes.RuleInput, "facts", "nodes[2].data.rule"),
            ],
            compiled.Diagnostics.Select(d => (d.Code, d.NodeId!, d.Path)));
        Assert.Equal("Rule 'has-title' is a 'check' rule; a Compute node runs a 'compute' rule.", compiled.Diagnostics[2].Message);
    }

    [Fact]
    public void FR513_a_rule_reading_an_input_its_place_cant_supply_is_DEF_RULE_INPUT_on_the_node()
    {
        // has-title reads the stage output, which a requirement can't (the stage hasn't run).
        var (_, diagnostics) = Validate(Edited(root => Data(root, "draft")["requires"] = new JsonArray(new JsonObject { ["rule"] = "has-title" })));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((DefinitionErrorCodes.RuleInput, "draft", "stages[0].requires[0].rule.inputs.post"), (diagnostic.Code, diagnostic.NodeId, diagnostic.Path));
    }

    [Fact]
    public void FR513_FR515_FR516_bad_rule_entries_and_a_node_without_its_rule_or_output_are_DEF_PARSE()
    {
        // A badly shaped entry is reported when the document is read (and the node isn't compiled until it reads).
        var shapes = Compile(Edited(root =>
        {
            Data(root, "draft")["validators"] = new JsonArray("editor", 42);
            Data(root, "draft")["requires"] = new JsonArray("editor");
        }));
        var missing = Compile(Edited(root =>
        {
            Data(root, "stats").Remove("rule");
            Data(root, "facts").Remove("output");
        }));

        Assert.Equal(
            [("draft", "nodes[0].data.validators[1]"), ("draft", "nodes[0].data.requires[0]")],
            shapes.Diagnostics.Select(d => (d.NodeId!, d.Path)));
        Assert.All(shapes.Diagnostics, d => Assert.Equal(DefinitionErrorCodes.Parse, d.Code));
        Assert.Equal(
            [(DefinitionErrorCodes.Parse, "stats", "nodes[1].data.rule"), (DefinitionErrorCodes.Parse, "facts", "nodes[2].data.output")],
            missing.Diagnostics.Select(d => (d.Code, d.NodeId!, d.Path)));
    }

    [Fact]
    public void FR515_a_compute_nodes_default_inputs_are_checked_for_an_upstream_producer()
    {
        // stats placed first reads post_draft (from its rule), which nothing before it produces.
        var compiled = Compile(Edited(root =>
        {
            var edges = root["edges"]!.AsArray();
            edges.Clear();
            foreach (var (id, source, target) in new[] { ("e1", "stats", "draft"), ("e2", "draft", "facts"), ("e3", "facts", "review"), ("e4", "review", "done") })
            {
                edges.Add(new JsonObject { ["id"] = id, ["source"] = source, ["target"] = target });
            }

            Data(root, "draft").Remove("veto");
        }));

        var diagnostic = Assert.Single(compiled.Diagnostics);
        Assert.Equal((CanvasCodes.Input, "stats", "nodes[1].data.rule"), (diagnostic.Code, diagnostic.NodeId, diagnostic.Path));
    }

    [Fact]
    public void FR513_FR515_FR516_a_canvas_pipeline_uses_the_rules_its_nodes_name_and_the_artefacts_they_read()
    {
        var spare = BriefPresent with { Key = "spare" };
        var content = Content() with { Rules = [HasTitle, BriefPresent, PostStats, BriefFacts, spare] };

        var users = UserPackUsage.UsersOf(content);
        var readiness = UserPackReadiness.Of(content, [], UserPackFixture.Official, TestContext.Current.CancellationToken);

        foreach (var rule in new[] { "has-title", "brief-present", "post-stats", "brief-facts" })
        {
            Assert.Equal([Key], users.PipelinesOf(PackComponentKind.Rule, rule));
        }

        Assert.Empty(users.Of(PackComponentKind.Rule, "spare"));
        Assert.Contains(new PackComponentRef(PackComponentKind.Rule, "spare"), readiness.UnusedComponents);
        Assert.DoesNotContain(new PackComponentRef(PackComponentKind.Rule, "post-stats"), readiness.UnusedComponents);
        Assert.Equal([Key], users.PipelinesOf(PackComponentKind.ArtifactTemplate, "post_stats"));
        Assert.Equal([Key], users.PipelinesOf(PackComponentKind.Agent, "editor"));
    }

    [Fact]
    public void FR513_rule_entries_on_a_node_with_no_place_for_them_are_DEF_PARSE_and_not_uses_of_the_rule()
    {
        var document = Edited(root =>
        {
            Data(root, "draft").Remove("validators");
            Data(root, "draft").Remove("veto");
            Data(root, "draft").Remove("requires");
            root["edges"]!.AsArray().RemoveAt(5); // the veto edge
            Data(root, "review")["requires"] = new JsonArray(new JsonObject { ["rule"] = "brief-present" });
            Data(root, "stats")["veto"] = new JsonArray(new JsonObject { ["rule"] = "has-title" });
            Data(root, "facts")["validators"] = new JsonArray("editor");
        });

        var compiled = Compile(document);
        var users = UserPackUsage.UsersOf(Content(document));

        Assert.Equal(
            [("stats", "nodes[1].data.veto"), ("facts", "nodes[2].data.validators"), ("review", "nodes[3].data.requires")],
            compiled.Diagnostics.Select(d => (d.NodeId!, d.Path)));
        Assert.All(compiled.Diagnostics, d => Assert.Equal(DefinitionErrorCodes.Parse, d.Code));
        Assert.Empty(users.PipelinesOf(PackComponentKind.Rule, "brief-present"));
        Assert.Empty(users.PipelinesOf(PackComponentKind.Rule, "has-title"));
        Assert.Empty(users.PipelinesOf(PackComponentKind.Agent, "editor"));
        Assert.Equal([Key], users.PipelinesOf(PackComponentKind.Rule, "post-stats"));
    }

    [Fact]
    public void FR515_a_yaml_compute_stage_with_no_inputs_whose_rule_reads_artefacts_stays_in_yaml_mode_with_a_reason()
    {
        var definition = Compile().Definition!;
        var noInputs = definition with { Stages = [.. definition.Stages.Select(s => s.Id == "stats" ? s with { Inputs = [] } : s)] };
        var briefOnly = definition with { Stages = [.. definition.Stages.Select(s => s.Id == "stats" ? s with { Inputs = ["brief"] } : s)] };

        Assert.Contains("a compute, fetch or render stage without inputs whose rule reads artefacts", CanvasExpressibility.Blockers(noInputs, Content()));
        Assert.Null(CanvasExpressibility.ToCanvas(noInputs, Content(), Title));
        Assert.Empty(CanvasExpressibility.Blockers(briefOnly, Content())); // inputs of its own lay out as written
        var document = CanvasExpressibility.ToCanvas(briefOnly, Content(), Title)!;
        Assert.Equal(["brief"], document.FindNode("stats")!.Data.Inputs);
    }

    [Fact]
    public void FR513_a_canvas_document_with_only_agent_entries_reads_and_writes_as_before()
    {
        var read = CanvasDocumentReader.Read(CanvasFixture.Document);
        var written = JsonNode.Parse(CanvasDocumentWriter.Write(read.Document!))!.AsObject();

        Assert.Empty(read.Diagnostics);
        Assert.Equal([CanvasCheck.OfAgent("editor")], read.Document!.FindNode("draft")!.Data.Validators);
        Assert.Equal("""["editor"]""", Data(written, "draft")["validators"]!.ToJsonString());
        Assert.Null(Data(written, "draft")["requires"]);
    }
}
