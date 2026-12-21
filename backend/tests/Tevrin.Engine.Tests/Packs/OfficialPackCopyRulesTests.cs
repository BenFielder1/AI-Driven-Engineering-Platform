using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// FR-624, §4.131 (1.1.0): the pure rules of project copies of official packs: a copy's pipelines name its own agents'
/// prompts (<see cref="OfficialPackCopy.LocalisePrompts"/>), the differences from its origin by component
/// (<see cref="PackCopyDiff"/>), and the built-ins only a copy keeps (<see cref="OfficialPackNames.KeptBuiltIns"/>).
/// </summary>
public class OfficialPackCopyRulesTests
{
    private static readonly HashSet<string> Agents = new(["cv-tailor", "fact-checker"], StringComparer.Ordinal);

    [Theory]
    [InlineData("    agent: { key: cv-tailor, prompt: careers.cv-tailor }", "    agent: { key: cv-tailor, prompt: cv-tailor }")]
    [InlineData("      - { key: cv-fact-checker, prompt: careers.fact-checker, inputs: [job] }", "      - { key: cv-fact-checker, prompt: fact-checker, inputs: [job] }")]
    [InlineData("        prompt: careers.fact-checker\n", "        prompt: fact-checker\n")]
    public void FR624_a_copys_pipeline_names_its_own_agents_prompts(string yaml, string expected)
    {
        var localised = OfficialPackCopy.LocalisePrompts(yaml, "careers", Agents);

        Assert.Equal(expected, localised);
    }

    [Theory]
    [InlineData("    agent: { key: scout, prompt: markets.scanner }")] // another pack's prompt
    [InlineData("    agent: { key: scout, prompt: careers.job-scout }")] // an agent the copy doesn't have
    [InlineData("    # prompt: careers.cv-tailor.v2")] // not a prompt name
    [InlineData("    description: see the reprompt: careers.cv-tailor")] // a word ending in prompt
    public void FR624_anything_else_is_left_as_it_is(string yaml) =>
        Assert.Equal(yaml, OfficialPackCopy.LocalisePrompts(yaml, "careers", Agents));

    [Fact]
    public void FR624_the_same_content_is_no_difference_whatever_its_json_spacing_or_line_endings()
    {
        var origin = UserPackFixture.Content;
        var copy = origin with
        {
            Agents = [.. origin.Agents.Select(a => a with { Prompt = a.Prompt.Replace("\n", "\r\n", StringComparison.Ordinal), PromptVersion = a.PromptVersion + 3 })],
            Artifacts = [.. origin.Artifacts.Select(a => a with { Schema = a.Schema is null ? null : "  " + a.Schema + "\n" })],
        };

        Assert.Empty(PackCopyDiff.Compare(origin, copy));
    }

    [Fact]
    public void FR624_differences_are_listed_by_kind_then_key_as_added_changed_or_removed()
    {
        var origin = UserPackFixture.Content;
        var copy = origin with
        {
            Agents = [.. origin.Agents.Where(a => a.Key != "editor").Select(a => a with { Title = a.Title + "!" })],
            Tools = [],
            Pipelines = [.. origin.Pipelines, origin.Pipelines[0] with { Key = "triage-2" }],
        };

        Assert.Equal(
            [
                new PackComponentDifference(PackComponentKind.Agent, "editor", PackComponentChange.Removed),
                new PackComponentDifference(PackComponentKind.Agent, "writer", PackComponentChange.Changed),
                new PackComponentDifference(PackComponentKind.Tool, "lookup", PackComponentChange.Removed),
                new PackComponentDifference(PackComponentKind.Pipeline, "triage-2", PackComponentChange.Added),
            ],
            PackCopyDiff.Compare(origin, copy));
    }

    [Fact]
    public void FR624_FR622_only_a_copy_keeps_its_origins_built_ins()
    {
        const string review = "    gate: { type: post_approval, modes: [strict], approves: post_draft }\n";
        var yaml = UserPackFixture.Edit(review, review + "    validate:\n      - { guard: careers.cv-traceability }\n");
        var copyScope = UserPackScope.For(
            UserPackFixture.Content, "triage", null, UserPackFixture.Official with { KeptBuiltIns = ["careers.cv-traceability", "careers.render"] });

        Assert.Contains((DefinitionErrorCodes.UserPackCode, "stages[1].validate[0].guard"), UserPackFixture.Diagnostics(yaml));
        Assert.DoesNotContain(UserPackFixture.Diagnostics(yaml, copyScope), d => d.Code == DefinitionErrorCodes.UserPackCode);
    }

    [Fact]
    public void FR624_secret_declarations_differ_by_description_provider_or_hosts()
    {
        UserPackSecret[] before = [new("TOKEN", "The API token.", UserPackSecretProvider.Publisher), new("OLD", null, UserPackSecretProvider.Either)];
        UserPackSecret[] after =
        [
            new("TOKEN", "The API token.", UserPackSecretProvider.Publisher),
            new("KEY", "A key.", UserPackSecretProvider.Consumer),
        ];
        var hosts = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["TOKEN"] = ["api.acme.test"] };

        Assert.Equal(
            [
                new PackSecretDifference("KEY", PackComponentChange.Added),
                new PackSecretDifference("OLD", PackComponentChange.Removed),
                new PackSecretDifference("TOKEN", PackComponentChange.Changed),
            ],
            PackCopyDiff.CompareSecrets(before, after, hostsAfter: hosts));
        Assert.Empty(PackCopyDiff.CompareSecrets(before, [before[0] with { Description = "The API token." }, before[1] with { Description = "" }]));
        Assert.Single(PackCopyDiff.CompareSecrets(before, [before[0] with { ProvidedBy = UserPackSecretProvider.Either }, before[1]]));
    }

    [Fact]
    public void FR624_a_copys_starting_content_reads_back_as_written()
    {
        var content = UserPackFixture.Content with { Secrets = [new UserPackSecret("TOKEN", "Token.", UserPackSecretProvider.Either)] };

        var read = OfficialPackCopy.ReadBase(OfficialPackCopy.WriteBase(content));

        Assert.NotNull(read);
        Assert.Empty(PackCopyDiff.Compare(content, read));
        Assert.Empty(PackCopyDiff.CompareSecrets(content.Secrets, read.Secrets));
        Assert.Null(OfficialPackCopy.ReadBase(null));
        Assert.Null(OfficialPackCopy.ReadBase("not json"));
    }

    [Theory]
    [InlineData("{\"limit\":100,\"url\":\"/markets\"}", "{ \"url\": \"/markets\", \"limit\": 1e2 }")]
    [InlineData("{\"limit\":1.5}", "{\"limit\":1.50}")]
    [InlineData("{\"limit\":-0.25}", "{\"limit\":-2.5E-1}")]
    [InlineData("{\"q\":\"caf\u00e9\"}", "{\"q\":\"café\"}")]
    [InlineData("{\"a\":[1,true,null]}", "{\"a\" : [ 1.0, true, null ]}")]
    public void FR624_a_kept_data_sources_fingerprint_survives_how_jsonb_writes_it_back(string stored, string source) =>
        Assert.Equal(OfficialPackNames.FingerprintOf(source), OfficialPackNames.FingerprintOf(stored));

    [Theory]
    [InlineData("{\"limit\":100}", "{\"limit\":101}")]
    [InlineData("{\"url\":\"/markets\"}", "{\"url\":\"/v2/markets\"}")]
    [InlineData("{\"a\":[1,2]}", "{\"a\":[2,1]}")]
    [InlineData("{\"a\":\"1\"}", "{\"a\":1}")]
    public void FR624_an_edited_data_source_has_another_fingerprint(string before, string after) =>
        Assert.NotEqual(OfficialPackNames.FingerprintOf(before), OfficialPackNames.FingerprintOf(after));

    /// <summary>FR-521: JSON a request can carry but no rule can store: a repeated key (which <c>JsonNode</c> refuses with
    /// an <see cref="ArgumentException"/>) and half a surrogate pair (which can't be read as text).</summary>
    public static TheoryData<string, string> Unstorable => new()
    {
        { "{\"base\":\"https://a.test\",\"shape\":{\"x\":\"1\"},\"shape\":{\"y\":\"2\"}}", "twice" },
        { "{\"base\":\"https://a.test\",\"title\":\"\\uD800\"}", "unpaired surrogate" },
        { "{\"base\":\"https://a.test\",\"\\uDC00\":1}", "unpaired surrogate" },
    };

    [Theory]
    [MemberData(nameof(Unstorable))]
    public void FR624_FR521_a_data_source_that_cant_be_stored_is_a_problem_never_an_exception(string definition, string problem)
    {
        var copy = new OfficialPackNames
        {
            CopyOf = "forecasting",
            KeptDataSources = new Dictionary<string, string>(StringComparer.Ordinal) { ["polymarket-market"] = "{}" },
        };

        Assert.Equal(definition, Engine.Domain.Rules.RuleDefinitionForm.Normalise(UserPackRuleType.Fetch, definition));
        Assert.Equal(definition, Engine.Domain.Rules.RuleDefinitionForm.Export(UserPackRuleType.Fetch, definition));
        Assert.NotNull(OfficialPackNames.FingerprintOf(definition));
        Assert.False(copy.KeepsDataSource("polymarket-market", UserPackRuleType.Fetch, definition));
        Assert.Equal(Engine.Domain.Rules.RuleOrigin.User, copy.OriginOf("polymarket-market", UserPackRuleType.Fetch, definition));
        Assert.Contains(problem, StoredJson.Problem(definition), StringComparison.Ordinal);
        var error = Assert.Single(Engine.Runtime.Packs.UserPackRules.Check("polymarket-market", "Market", UserPackRuleType.Fetch, definition, "[]", copy, TestContext.Current.CancellationToken));
        Assert.Equal((EngineErrorCodes.Validation, "definition"), (error.Code, error.Field));
    }
}
