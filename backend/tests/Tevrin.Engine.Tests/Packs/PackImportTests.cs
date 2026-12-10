using System.IO.Compression;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using static Tevrin.Engine.Tests.Packs.PackArchiveTests;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-453, FR-454, FR-458, FR-462, §4.104 (1.0.0 M90): pack files in and out. An exported pack imports into an
/// empty pack with the same snapshot hash; an import replaces same-key components only after confirmation.</summary>
public sealed class PackImportTests
{
    /// <summary>The fixture pack without its tool (tools are imported from M91), with text that needs escaping.</summary>
    private static UserPackContent RoundTripContent { get; } = new()
    {
        Agents =
        [
            Writer with { Tools = [], Title = "Writer \"W\" — ✍️", Prompt = "Write a post from {{brief}}.\r\nKeep it short: no more than 200 words.\n" },
            Editor,
        ],
        Artifacts = [Brief with { Skeleton = "# Brief\n\n- \"goal\": \\n\ttab\u0085\n" }, PostDraft],
        Flows = [new UserPackFlow("drafts", "Drafts", UserPackFlowKind.Variants, """{"agent":"writer","count":3,"select":{"agent":"editor"}}""")],
        Pipelines = [Triage with { Yaml = Edit("agent: { key: writer, prompt: writer, tools: [lookup] }", "agent: { key: writer, prompt: writer }") }],
    };

    [Fact]
    public void FR462_4_104_an_exported_pack_imported_into_an_empty_pack_has_the_same_snapshot_hash()
    {
        var original = UserPackCompiler.Compile(RoundTripContent, null, Official, TestContext.Current.CancellationToken);
        Assert.True(original.IsValid, string.Join("; ", original.Diagnostics));

        var files = PackArchive.ReadZip("pack.zip", PackExport.Write("Triage pack", RoundTripContent));
        var import = PackImportReader.Read(files);
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, import, TestContext.Current.CancellationToken);

        Assert.Empty(plan.Problems);
        Assert.Empty(plan.LimitErrors);
        Assert.Empty(plan.Replaced);
        var imported = UserPackCompiler.Compile(plan.Merged, null, Official, TestContext.Current.CancellationToken);
        Assert.True(imported.IsValid, string.Join("; ", imported.Diagnostics));
        Assert.Equal(original.Snapshot!.ContentHash, imported.Snapshot!.ContentHash);
        Assert.Equal(original.Snapshot.Json, imported.Snapshot.Json);
    }

    [Fact]
    public void FR522_4_104_secret_declarations_round_trip_through_an_export_with_the_same_hash_and_no_value()
    {
        var content = RoundTripContent with
        {
            Secrets = [new UserPackSecret("ACME_KEY", "Your \"Acme\" key", UserPackSecretProvider.Consumer), new UserPackSecret("BASE", null, UserPackSecretProvider.Publisher)],
            SecretNames = ["ACME_KEY", "BASE"],
        };
        var original = UserPackCompiler.Compile(content, null, Official, TestContext.Current.CancellationToken);

        var files = PackArchive.ReadZip("pack.zip", PackExport.Write("Triage pack", content));
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, PackImportReader.Read(files), TestContext.Current.CancellationToken);

        Assert.Empty(plan.Problems);
        Assert.Equal(content.Secrets, plan.Merged.Secrets);
        var imported = UserPackCompiler.Compile(plan.Merged, null, Official, TestContext.Current.CancellationToken);
        Assert.Equal(original.Snapshot!.ContentHash, imported.Snapshot!.ContentHash);
        Assert.Contains("provided_by: consumer", PackExport.Files("Triage pack", content).Single(f => f.Path == "tevrin-pack.yaml").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR522_a_bad_secret_declaration_in_the_manifest_is_a_problem()
    {
        var files = PackArchive.ReadZip("pack.zip", PackExport.Write("Triage pack", RoundTripContent with
        {
            Secrets = [new UserPackSecret("OK", new string('d', 1_001), UserPackSecretProvider.Either)],
        }));

        Assert.Contains(PackImportReader.Read(files).Problems, p => p.Message.StartsWith("secrets.OK.description:", StringComparison.Ordinal));
    }

    [Fact]
    public void FR462_the_export_is_deterministic_sorted_and_has_the_FR_462_layout()
    {
        var first = PackExport.Write("Triage pack", Content);
        var second = PackExport.Write("Triage pack", Content with { Agents = [.. Content.Agents.Reverse()] });

        Assert.Equal(first, second);
        using var archive = new ZipArchive(new MemoryStream(first));
        Assert.Equal(
            ["agents/editor.md", "agents/writer.md", "artifacts/post_draft.schema.json", "pipelines/triage.pipeline.yaml", "tevrin-pack.yaml", "tools/lookup.tool.json"],
            archive.Entries.Select(e => e.FullName));
        Assert.All(archive.Entries, e => Assert.Equal(PackExport.EntryTime.DateTime, e.LastWriteTime.DateTime));
    }

    [Fact]
    public void FR462_4_104_an_exported_tool_has_no_secret_values_only_the_names_its_headers_reference()
    {
        var tool = PackExport.Files("Triage pack", Content).Single(f => f.Path == "tools/lookup.tool.json").Text;

        Assert.Contains("\"Authorization\": \"Bearer {{secret.TOKEN}}\"", tool, StringComparison.Ordinal);
        Assert.DoesNotContain("value", tool, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FR453_an_agent_file_is_front_matter_then_the_prompt()
    {
        var import = Read(("agents/writer.md", "---\r\ntitle: Writer\r\ndescription: Writes.\r\nmodel: gpt-x\r\ntools: [lookup]\r\nprompt_version: 3\r\n---\r\nLine one.\r\n---\r\nLine two.\r\n"));

        var agent = Assert.Single(import.Agents);
        Assert.Empty(import.Problems);
        Assert.Equal(("Writer", "Writes.", "gpt-x", 3), (agent.Title, agent.Description, agent.Model, agent.PromptVersion));
        Assert.Equal(["lookup"], agent.Tools);
        Assert.Equal("Line one.\r\n---\r\nLine two.\r\n", agent.Prompt);
    }

    [Theory]
    [InlineData("Just a prompt.", "front matter")]
    [InlineData("---\ntitle: Writer\n---\n", "prompt: ")]
    [InlineData("---\nkey: editor\n---\nWrite.", "key: ")]
    [InlineData("---\nauthor: me\n---\nWrite.", "author: ")]
    [InlineData("---\ntools: lookup\n---\nWrite.", "tools: ")]
    [InlineData("---\ntitle: !!str Writer\n---\nWrite.", "tags")]
    public void FR453_an_agent_file_without_front_matter_or_with_a_bad_field_is_a_problem(string text, string expected)
    {
        var import = Read(("agents/writer.md", text));

        Assert.Empty(import.Agents);
        Assert.Contains(import.Problems, p => p.Path == "agents/writer.md" && p.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void FR454_a_schema_file_alone_adds_a_json_template_titled_by_the_schema_or_keeps_a_replaced_templates_settings()
    {
        var import = Read(("artifacts/report.schema.json", """{ "title": "Report", "type": "object" }"""), ("artifacts/brief.schema.json", """{ "type": "object" }"""));

        var plan = PackImportPlanner.Plan(Content, import, TestContext.Current.CancellationToken);

        Assert.Empty(plan.Problems);
        var report = plan.Merged.Artifacts.Single(a => a.Key == "report");
        Assert.Equal(("Report", UserPackArtifactFormat.Json, ArtifactApproval.Required, CascadeMode.Downstream, ArtifactScope.Run), (report.Title, report.Format, report.Approval, report.Cascade, report.Scope));
        var brief = plan.Merged.Artifacts.Single(a => a.Key == "brief");
        Assert.Equal((Brief.Title, UserPackArtifactFormat.Json, Brief.Approval, (string?)null), (brief.Title, brief.Format, brief.Approval, brief.Skeleton));
        Assert.Equal([new PackComponentRef(PackComponentKind.ArtifactTemplate, "brief")], plan.Replaced);
        Assert.Equal([new PackComponentRef(PackComponentKind.ArtifactTemplate, "report")], plan.Added);
    }

    [Fact]
    public void FR454_an_invalid_schema_and_a_manifest_of_another_format_are_problems()
    {
        var import = Read(("artifacts/bad.schema.json", """{ "type": 12 }"""), ("artifacts/broken.schema.json", "{"), ("tevrin-pack.yaml", "format: 2\ntitle: Old\n"));

        var plan = PackImportPlanner.Plan(UserPackContent.Empty, import, TestContext.Current.CancellationToken);

        Assert.Contains(plan.Problems, p => p.Path == "artifacts/bad.schema.json" && p.Message.StartsWith("schema: ", StringComparison.Ordinal));
        Assert.Contains(plan.Problems, p => p.Path == "artifacts/broken.schema.json");
        Assert.Contains(plan.Problems, p => p.Path == "tevrin-pack.yaml" && p.Message.StartsWith("format: ", StringComparison.Ordinal));
    }

    [Fact]
    public void FR462_replacing_lists_the_components_and_FR453_a_changed_prompt_goes_up_by_one_an_unchanged_one_keeps_its_version()
    {
        var import = Read(
            ("agents/writer.md", $"---\ntitle: Writer 2\n---\n{Writer.Prompt}"),
            ("agents/editor.md", "---\ntitle: Editor\nprompt_version: 1\n---\nCheck it again."),
            ("agents/critic.md", "---\ntitle: Critic\nprompt_version: 4\n---\nCriticise."));

        var plan = PackImportPlanner.Plan(Content with { Tools = [], Agents = [Writer with { Tools = [] }, Editor] }, import, TestContext.Current.CancellationToken);

        Assert.Empty(plan.Problems);
        Assert.Equal(["agent critic"], PackImportPlanner.Describe(plan.Added));
        Assert.Equal(["agent writer", "agent editor"], PackImportPlanner.Describe(plan.Replaced));
        var versions = plan.Merged.Agents.ToDictionary(a => a.Key, a => a.PromptVersion);
        Assert.Equal((1, 3, 4), (versions["writer"], versions["editor"], versions["critic"]));
    }

    [Fact]
    public void FR458_FR462_a_flow_may_name_an_agent_of_the_same_upload_but_not_an_unknown_one_and_FR513_a_rule_needs_checks()
    {
        var import = Read(
            ("agents/judge.md", "---\ntitle: Judge\n---\nPick one."),
            ("flows/pick.flow.yaml", "title: Pick\nkind: variants\nconfig:\n  agent: writer\n  count: 2\n  select: { agent: judge }\n"),
            ("flows/ghost.flow.yaml", "title: Ghost\nkind: ensemble\nconfig:\n  agents: [writer, nobody]\n  aggregator: judge\n"),
            ("flows/odd.flow.yaml", "title: Odd\nkind: chorus\n"),
            ("rules/price.rule.yaml", "type: check\n"));

        var plan = PackImportPlanner.Plan(Content, import, TestContext.Current.CancellationToken);

        Assert.Equal(3, plan.Problems.Count);
        Assert.Contains(plan.Problems, p => p.Path == "flows/odd.flow.yaml" && p.Message.StartsWith("kind: ", StringComparison.Ordinal));
        Assert.Contains(plan.Problems, p => p.Path == "flows/ghost.flow.yaml" && p.Message.StartsWith("config.agents[1]: ", StringComparison.Ordinal));
        // FR-513 (M94): rules import now; one with no checks is a definition problem, at the file.
        Assert.Contains(plan.Problems, p => p.Path == "rules/price.rule.yaml" && p.Message.Contains("DEF_PARSE", StringComparison.Ordinal));
    }

    [Fact]
    public void FR462_4_103_an_import_past_a_count_limit_is_LIMIT_EXCEEDED_naming_it()
    {
        var full = Content with
        {
            Tools = [],
            Agents = [.. Enumerable.Range(0, PackLimits.MaxAgents).Select(i => Writer with { Key = $"agent-{i:00}", Tools = [] })],
        };

        var plan = PackImportPlanner.Plan(full, Read(("agents/one-more.md", "---\ntitle: One more\n---\nHi.")), TestContext.Current.CancellationToken);

        Assert.Empty(plan.Problems);
        var limit = Assert.Single(plan.LimitErrors);
        Assert.Equal((EngineErrorCodes.LimitExceeded, PackLimits.Names.Agents), (limit.Code, limit.Reason));
    }

    [Fact]
    public void FR462_an_agent_naming_a_tool_the_pack_hasnt_and_an_empty_upload_are_problems()
    {
        var import = Read(("agents/writer.md", "---\ntools: [missing]\n---\nWrite."));

        Assert.Contains(PackImportPlanner.Plan(UserPackContent.Empty, import, TestContext.Current.CancellationToken).Problems, p => p.Message.StartsWith("tools: ", StringComparison.Ordinal));
        Assert.Single(PackImportPlanner.Plan(UserPackContent.Empty, PackImportReader.Read(new PackFileSet([], [])), TestContext.Current.CancellationToken).Problems);
    }

    [Fact]
    public void FR462_yaml_reads_with_the_safe_reader_and_writes_text_that_reads_back_unchanged()
    {
        var tricky = "line\nbreak \"quoted\" \\ back\ttab \u2028 ✍️ \u0001 end";

        var (value, problem) = PackYaml.Read($"text: {PackYaml.Quote(tricky)}\nnumber: -1.50\nflag: true\nnothing: ~\nword: yes\n");

        Assert.Null(problem);
        Assert.Equal(tricky, value!.Value.GetProperty("text").GetString());
        Assert.Equal("-1.50", value.Value.GetProperty("number").GetRawText());
        Assert.True(value.Value.GetProperty("flag").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, value.Value.GetProperty("nothing").ValueKind);
        Assert.Equal("yes", value.Value.GetProperty("word").GetString());
        Assert.NotNull(PackYaml.Read("a: 1\na: 2\n").Problem);
        Assert.NotNull(PackYaml.Read("a: &x [1]\nb: !!python/object x\n").Problem);
    }

    [Fact]
    public void FR455_FR462_an_exported_pack_with_its_tool_imports_with_the_tool_and_no_secret_values()
    {
        var files = PackArchive.ReadZip("pack.zip", PackExport.Write("Triage pack", Content));
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, PackImportReader.Read(files), TestContext.Current.CancellationToken);

        Assert.True(plan.IsValid, string.Join("; ", plan.Problems.Select(p => $"{p.Path}: {p.Message}")));
        var tool = Assert.Single(plan.Merged.Tools);
        Assert.Equal(
            (Lookup.Key, Lookup.Title, Lookup.Description, Lookup.Method, Lookup.Url, Lookup.Tier),
            (tool.Key, tool.Title, tool.Description, tool.Method, tool.Url, tool.Tier));
        Assert.Equal(Lookup.Headers, tool.Headers);
        Assert.Equal(["TOKEN"], tool.SecretNames);
        Assert.Contains(plan.Added, c => c.Kind == PackComponentKind.Tool && c.Key == "lookup");
    }

    [Fact]
    public void FR455_FR462_a_tool_file_without_a_tier_takes_the_methods_minimum()
    {
        var import = Read(("tools/remove.tool.json", """
            { "title": "Remove", "description": "Removes an order.", "inputSchema": { "type": "object", "properties": { "id": { "type": "string" } } },
              "method": "delete", "url": "https://api.acme.test/orders/{id}", "headers": {} }
            """));

        var plan = PackImportPlanner.Plan(UserPackContent.Empty, import, TestContext.Current.CancellationToken);

        Assert.True(plan.IsValid, string.Join("; ", plan.Problems.Select(p => p.Message)));
        Assert.Equal(("DELETE", ToolTier.Destructive), (plan.Merged.Tools[0].Method, plan.Merged.Tools[0].Tier));
    }

    [Theory]
    [InlineData("""{ "title": "T", "description": "D", "inputSchema": { "type": "object" }, "method": "GET", "url": "http://api.acme.test/" }""", "url: ")]
    [InlineData("""{ "title": "T", "description": "D", "inputSchema": { "type": "object" }, "method": "GET", "url": "https://10.0.0.5/" }""", "url: ")]
    [InlineData("""{ "title": "T", "description": "D", "inputSchema": { "type": "object" }, "method": "DELETE", "url": "https://api.acme.test/", "tier": "read" }""", "tier: ")]
    [InlineData("""{ "title": "T", "description": "D", "inputSchema": { "type": "object" }, "method": "GET", "url": "https://api.acme.test/", "headers": { "Authorization": "Bearer sk-live" } }""", "headers: ")]
    [InlineData("""{ "title": "T", "description": "D", "inputSchema": { "type": "object" }, "method": "GET", "url": "https://api.acme.test/", "secrets": { "TOKEN": "v" } }""", "secrets: ")]
    [InlineData("""{ "title": "T", "description": "D", "inputSchema": { "type": "string" }, "method": "GET", "url": "https://api.acme.test/" }""", "inputSchema: ")]
    [InlineData("""[1]""", "")]
    public void FR455_FR462_a_tool_file_outside_the_rules_or_carrying_secret_values_is_a_problem(string json, string prefix)
    {
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, Read(("tools/t-one.tool.json", json)), TestContext.Current.CancellationToken);

        Assert.False(plan.IsValid);
        Assert.Contains(plan.Problems, p => p.Path == "tools/t-one.tool.json" && p.Message.StartsWith(prefix, StringComparison.Ordinal));
    }

    [Fact]
    public void FR455_FR462_an_import_over_the_tool_limit_is_LIMIT_EXCEEDED()
    {
        var existing = UserPackContent.Empty with { Tools = [.. Enumerable.Range(0, PackLimits.MaxTools).Select(i => Lookup with { Key = $"tool-{i:00}" })] };

        var plan = PackImportPlanner.Plan(existing, Read(("tools/one-more.tool.json", PackExport.Files("p", Content).Single(f => f.Path == "tools/lookup.tool.json").Text)), TestContext.Current.CancellationToken);

        Assert.Contains(plan.LimitErrors, e => e.Code == EngineErrorCodes.LimitExceeded);
    }

    private static PackImport Read(params (string Path, string Text)[] files) =>
        PackImportReader.Read(PackArchive.ReadZip("pack.zip", Zip([.. files.Select(f => (f.Path, PackArchiveTests.Text(f.Text)))])));
}
