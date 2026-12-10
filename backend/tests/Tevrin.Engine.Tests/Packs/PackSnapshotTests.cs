using System.Security.Cryptography;
using System.Text;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-463, §4.104 (1.0.0): the pack snapshot's canonical JSON and content hash, and every §4.104 example.</summary>
public sealed class PackSnapshotTests
{
    private static PackSnapshot Snapshot(UserPackContent? content = null, string yaml = PipelineYaml) =>
        PackSnapshot.From(content ?? Content, Definitions(yaml));

    private static string Hash(UserPackContent? content = null) => Snapshot(content).ContentHash;

    [Fact]
    public void FR463_4_104_the_canonical_json_is_exact()
    {
        var content = new UserPackContent { Agents = [new UserPackAgent("a1", "T", "D", "P", 1, null, ["t"])] };

        var snapshot = PackSnapshot.From(content, new Dictionary<string, PipelineDefinition>());

        const string expected =
            """{"agents":[{"description":"D","key":"a1","model":null,"prompt":"P","promptVersion":1,"title":"T","tools":["t"]}],"artifacts":[],"flows":[],"format":1,"pipelines":[],"rules":[],"tools":[]}""";
        Assert.Equal(expected, snapshot.Json);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(expected))), snapshot.ContentHash);
    }

    [Fact]
    public void FR463_4_104_the_hash_is_lowercase_hex_SHA256_of_the_UTF8_json()
    {
        var snapshot = Snapshot();

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.Json))), snapshot.ContentHash);
        Assert.Matches("^[0-9a-f]{64}$", snapshot.ContentHash);
    }

    [Fact]
    public void FR463_4_104_strings_escape_only_quote_backslash_and_control_characters_with_LF_line_endings()
    {
        var content = new UserPackContent { Agents = [Writer with { Prompt = "a\"b\\c\td\r\ne é" }] };

        var json = PackSnapshot.From(content, new Dictionary<string, PipelineDefinition>()).Json;

        Assert.Contains("\"prompt\":\"a\\\"b\\\\c\\u0009d\\u000ae é\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void FR463_4_104_a_pipeline_is_its_compiled_definition_canonical_json()
    {
        var json = Snapshot().Json;

        Assert.Contains("\"pipelines\":[{\"definition\":" + DefinitionHash.CanonicalJson(Parse(PipelineYaml)) + ",\"id\":\"triage\"}]", json, StringComparison.Ordinal);
    }

    [Fact]
    public void FR463_4_104_components_are_sorted_by_key_so_insertion_order_doesnt_change_the_hash()
    {
        var reversed = Content with
        {
            Agents = [.. Content.Agents.Reverse()],
            Artifacts = [.. Content.Artifacts.Reverse()],
            Tools = [Lookup with { Headers = new Dictionary<string, string>(StringComparer.Ordinal) { ["Accept"] = "application/json", ["Authorization"] = "Bearer {{secret.TOKEN}}" } }],
        };

        Assert.Equal(Snapshot().Json, Snapshot(reversed).Json);
        Assert.True(Snapshot().Json.IndexOf("\"key\":\"editor\"", StringComparison.Ordinal) < Snapshot().Json.IndexOf("\"key\":\"writer\"", StringComparison.Ordinal));
    }

    [Fact]
    public void FR463_4_104_stored_json_is_canonicalised_so_formatting_and_key_order_dont_change_the_hash()
    {
        var reformatted = Content with
        {
            Artifacts = [Brief, PostDraft with { Schema = "{\n  \"required\" : [ \"title\" ],\n  \"type\":\"object\"\n}" }],
        };

        Assert.Equal(Hash(), Hash(reformatted));
        Assert.Contains("\"schema\":{\"required\":[\"title\"],\"type\":\"object\"}", Snapshot().Json, StringComparison.Ordinal);
    }

    [Fact]
    public void FR463_4_104_example_moving_a_node_on_the_canvas_doesnt_change_the_hash()
    {
        // The canvas document (positions included) isn't in the snapshot; only the definition it compiles to is.
        var before = Content with { Pipelines = [Triage with { Mode = UserPackPipelineMode.Canvas, Canvas = """{"nodes":[{"id":"draft","position":{"x":0,"y":0}}],"edges":[]}""" }] };
        var after = Content with { Pipelines = [Triage with { Mode = UserPackPipelineMode.Canvas, Canvas = """{"nodes":[{"id":"draft","position":{"x":240,"y":80}}],"edges":[]}""" }] };

        Assert.Equal(Hash(before), Hash(after));
    }

    [Fact]
    public void FR463_4_104_example_changing_one_character_of_a_prompt_changes_the_hash() =>
        Assert.NotEqual(Hash(), Hash(Content with { Agents = [Writer with { Prompt = Writer.Prompt + "!" }, Editor] }));

    [Fact]
    public void FR463_4_104_example_replacing_a_tools_secret_value_doesnt_change_the_hash()
    {
        // A secret value lives only in the host's encrypted store: the content (and so the snapshot) has no place for it,
        // and the tool carries only the names its headers reference.
        var snapshot = Snapshot();

        Assert.Contains("\"secretNames\":[\"TOKEN\"]", snapshot.Json, StringComparison.Ordinal);
        Assert.Contains("\"Authorization\":\"Bearer {{secret.TOKEN}}\"", snapshot.Json, StringComparison.Ordinal);
        Assert.Equal(snapshot.ContentHash, Snapshot(Content with { SecretNames = ["TOKEN"] }).ContentHash);
    }

    [Fact]
    public void FR463_4_104_example_renaming_a_secret_changes_the_hash()
    {
        var renamed = Content with
        {
            Tools = [Lookup with { Headers = new Dictionary<string, string>(StringComparer.Ordinal) { ["Authorization"] = "Bearer {{secret.API_TOKEN}}", ["Accept"] = "application/json" } }],
            SecretNames = ["API_TOKEN"],
        };

        Assert.NotEqual(Hash(), Hash(renamed));
        Assert.Equal(["API_TOKEN"], renamed.Tools[0].SecretNames);
    }

    [Fact]
    public void FR463_4_104_example_two_packs_built_from_the_same_export_have_equal_hashes()
    {
        // A second pack rebuilt component by component (new instances, another order, CRLF text as a Windows file gives).
        var rebuilt = new UserPackContent
        {
            Tools = [Lookup with { Headers = new Dictionary<string, string>(Lookup.Headers, StringComparer.Ordinal) }],
            Pipelines = [Triage with { Yaml = PipelineYaml.Replace("\n", "\r\n", StringComparison.Ordinal) }],
            Artifacts = [PostDraft, Brief with { Skeleton = "# Brief\r\n" }],
            Agents = [Editor, Writer with { Tools = [.. Writer.Tools] }],
        };

        Assert.Equal(Hash(), PackSnapshot.From(rebuilt, Definitions(PipelineYaml.Replace("\n", "\r\n", StringComparison.Ordinal))).ContentHash);
    }

    [Fact]
    public void FR463_4_104_the_pack_title_secret_names_list_and_rule_examples_are_not_in_the_hash()
    {
        var rule = new UserPackRule("price-check", UserPackRuleType.Check, "Price check", """{"check":"x"}""", """[{"in":1}]""");
        var withRule = Content with { Rules = [rule] };

        Assert.Equal(Hash(withRule), Hash(withRule with { Rules = [rule with { Examples = """[{"in":2}]""" }] }));
        Assert.Equal(Hash(withRule), Hash(withRule with { Rules = [rule with { Title = "Renamed" }] }));
        Assert.NotEqual(Hash(withRule), Hash(withRule with { Rules = [rule with { Definition = """{"check":"y"}""" }] }));
        Assert.Equal(Hash(), Hash(Content with { SecretNames = [] }));
    }

    [Fact]
    public void FR463_4_104_flows_are_in_the_snapshot()
    {
        var flow = new UserPackFlow("panel", "Panel", UserPackFlowKind.Ensemble, """{"agents":["writer","editor"],"aggregator":"editor"}""");

        var json = Snapshot(Content with { Flows = [flow] }).Json;

        Assert.Contains("\"flows\":[{\"config\":{\"agents\":[\"writer\",\"editor\"],\"aggregator\":\"editor\"},\"key\":\"panel\",\"kind\":\"ensemble\",\"title\":\"Panel\"}]", json, StringComparison.Ordinal);
    }

    [Fact]
    public void FR463_4_104_a_tool_has_every_spec_field()
    {
        var json = Snapshot().Json;

        Assert.Contains(
            "\"tools\":[{\"description\":\"Looks up an order.\",\"headers\":{\"Accept\":\"application/json\",\"Authorization\":\"Bearer {{secret.TOKEN}}\"},"
            + "\"inputSchema\":{\"properties\":{\"id\":{\"type\":\"string\"}},\"type\":\"object\"},\"key\":\"lookup\",\"method\":\"GET\","
            + "\"secretNames\":[\"TOKEN\"],\"tier\":\"read\",\"title\":\"Lookup\",\"url\":\"https://api.acme.test/orders/{id}\"}]",
            json,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FR522_a_pack_without_secret_rows_keeps_its_hash_and_has_no_secrets_key() =>
        Assert.DoesNotContain("\"secrets\"", Snapshot(Content with { Secrets = [] }).Json, StringComparison.Ordinal);

    [Fact]
    public void FR522_secrets_name_description_and_provider_are_in_the_snapshot_and_the_hash()
    {
        var secret = new UserPackSecret("ACME_KEY", "Your Acme key", UserPackSecretProvider.Consumer);
        var withSecret = Content with { Secrets = [secret] };

        Assert.Contains(
            "\"secrets\":[{\"description\":\"Your Acme key\",\"name\":\"ACME_KEY\",\"providedBy\":\"consumer\"}]",
            Snapshot(withSecret).Json,
            StringComparison.Ordinal);
        Assert.NotEqual(Hash(), Hash(withSecret));
        Assert.NotEqual(Hash(withSecret), Hash(Content with { Secrets = [secret with { ProvidedBy = UserPackSecretProvider.Either }] }));
        Assert.NotEqual(Hash(withSecret), Hash(Content with { Secrets = [secret with { Description = "Changed" }] }));
    }

    [Fact]
    public void FR522_a_published_version_reads_its_secrets_back()
    {
        var secret = new UserPackSecret("ACME_KEY", null, UserPackSecretProvider.Either);
        var snapshot = PackSnapshot.FromStored(Snapshot(Content with { Secrets = [secret] }).Json)!;

        Assert.Equal([secret], Tevrin.Engine.Runtime.Packs.UserPackVersion.FromSnapshot(snapshot)!.Secrets);
    }

    [Fact]
    public void FR463_a_pipeline_without_a_compiled_definition_is_refused() =>
        Assert.Throws<ArgumentException>(() => PackSnapshot.From(Content, new Dictionary<string, PipelineDefinition>()));
}
