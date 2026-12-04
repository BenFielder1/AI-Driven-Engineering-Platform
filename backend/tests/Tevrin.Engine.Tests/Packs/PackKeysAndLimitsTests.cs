using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-452, §4.103 (1.0.0): component keys, pack slugs (every row of §4.103's slug table) and pack limits.</summary>
public sealed class PackKeysAndLimitsTests
{
    // ---- slugs: §4.103's table ----

    [Fact]
    public void FR452_4_103_acme_triage_is_accepted() => Assert.Null(PackKeys.CheckSlug("acme-triage"));

    [Theory]
    [InlineData("Acme")] // uppercase
    [InlineData("ab")] // too short
    [InlineData("acme--triage")]
    [InlineData("acme-")]
    public void FR452_4_103_a_malformed_slug_is_400_VALIDATION(string slug)
    {
        var error = PackKeys.CheckSlug(slug);

        Assert.Equal((EngineErrorCodes.Validation, PackKeys.SlugField), (error?.Code, error?.Field));
    }

    [Fact]
    public void FR452_4_103_coach_is_409_PACK_SLUG_TAKEN_reserved() =>
        Assert.Equal(EngineErrorCodes.PackSlugTaken, PackKeys.CheckSlug("coach")?.Code);

    [Theory]
    [InlineData("sdlc")]
    [InlineData("careers")]
    [InlineData("studio")]
    [InlineData("forecasting")]
    [InlineData("markets")]
    [InlineData("tevrin")]
    [InlineData("engine")]
    [InlineData("official")]
    [InlineData("admin")]
    [InlineData("api")]
    [InlineData("auth")]
    [InlineData("new")]
    public void FR452_4_103_every_reserved_word_is_PACK_SLUG_TAKEN(string slug) =>
        Assert.Equal(EngineErrorCodes.PackSlugTaken, PackKeys.CheckSlug(slug)?.Code);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1acme")]
    [InlineData("acme_triage")]
    [InlineData("acme-triage\n")]
    [InlineData("a2345678901234567890123456789012345678901")] // 41 characters
    public void FR452_4_103_other_malformed_slugs_are_VALIDATION(string? slug) =>
        Assert.Equal(EngineErrorCodes.Validation, PackKeys.CheckSlug(slug)?.Code);

    [Fact]
    public void FR452_4_103_a_40_character_slug_is_accepted() =>
        Assert.Null(PackKeys.CheckSlug("a" + new string('b', 39)));

    [Fact]
    public void FR452_4_103_reserved_words_compare_case_insensitively() => Assert.True(PackKeys.IsReservedSlug("Coach"));

    // ---- component keys ----

    [Theory]
    [InlineData(PackComponentKind.ArtifactTemplate, "post_draft", true)]
    [InlineData(PackComponentKind.ArtifactTemplate, "post-draft", false)]
    [InlineData(PackComponentKind.Agent, "writer-2", true)]
    [InlineData(PackComponentKind.Agent, "writer_2", false)]
    [InlineData(PackComponentKind.Tool, "lookup", true)]
    [InlineData(PackComponentKind.Flow, "x", false)] // too short
    [InlineData(PackComponentKind.Pipeline, "Triage", false)]
    [InlineData(PackComponentKind.Pipeline, "2triage", false)]
    [InlineData(PackComponentKind.Rule, "price-check", true)]
    public void FR452_4_103_component_keys(PackComponentKind kind, string key, bool valid)
    {
        Assert.Equal(valid, PackKeys.IsValidKey(kind, key));
        Assert.Equal(valid ? null : EngineErrorCodes.Validation, PackKeys.CheckKey(kind, key)?.Code);
    }

    [Fact]
    public void FR452_4_103_a_key_is_at_most_40_characters()
    {
        Assert.True(PackKeys.IsValidKey(PackComponentKind.Agent, "a" + new string('b', 39)));
        Assert.False(PackKeys.IsValidKey(PackComponentKind.Agent, "a" + new string('b', 40)));
    }

    [Fact]
    public void FR452_4_105_the_pipeline_id_is_the_key_then_slug_dot_key()
    {
        Assert.Equal("triage", PackKeys.PipelineId(null, "triage"));
        Assert.Equal("acme-triage.triage", PackKeys.PipelineId("acme-triage", "triage"));
    }

    // ---- limits ----

    [Theory]
    [InlineData(PackComponentKind.Agent, 30)]
    [InlineData(PackComponentKind.ArtifactTemplate, 50)]
    [InlineData(PackComponentKind.Tool, 20)]
    [InlineData(PackComponentKind.Rule, 60)]
    [InlineData(PackComponentKind.Flow, 20)]
    [InlineData(PackComponentKind.Pipeline, 5)]
    public void FR452_4_103_adding_past_a_count_limit_is_409_LIMIT_EXCEEDED_naming_it(PackComponentKind kind, int max)
    {
        Assert.Equal(max, PackLimits.MaxCount(kind));
        Assert.Null(PackLimits.CheckAdd(kind, max - 1));

        var error = PackLimits.CheckAdd(kind, max);
        Assert.Equal(EngineErrorCodes.LimitExceeded, error?.Code);
        Assert.False(string.IsNullOrEmpty(error?.Reason));
        Assert.Contains(max.ToString(System.Globalization.CultureInfo.InvariantCulture), error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR452_4_103_twenty_secrets()
    {
        Assert.Null(PackLimits.CheckAddSecret(19));
        Assert.Equal((EngineErrorCodes.LimitExceeded, PackLimits.Names.Secrets), (PackLimits.CheckAddSecret(20)?.Code, PackLimits.CheckAddSecret(20)?.Reason));
    }

    [Fact]
    public void FR452_4_103_a_prompt_is_at_most_60000_characters()
    {
        Assert.Null(PackLimits.CheckPrompt(new string('a', 60_000)));
        Assert.Equal(PackLimits.Names.Prompt, PackLimits.CheckPrompt(new string('a', 60_001))?.Reason);
    }

    [Fact]
    public void FR452_4_103_a_schema_is_at_most_100_KB_in_UTF8_bytes()
    {
        Assert.Null(PackLimits.CheckSchema(new string('a', 100 * 1024)));
        Assert.Equal(PackLimits.Names.Schema, PackLimits.CheckSchema(new string('a', 100 * 1024 + 1))?.Reason);
        Assert.NotNull(PackLimits.CheckSchema(new string('é', 51 * 1024))); // 2 bytes each
    }

    [Fact]
    public void FR452_4_103_a_canvas_is_at_most_500_KB_and_60_nodes()
    {
        static string Canvas(int nodes) =>
            "{\"nodes\":[" + string.Join(',', Enumerable.Range(0, nodes).Select(i => $"{{\"id\":\"n{i}\"}}")) + "],\"edges\":[]}";

        Assert.Null(PackLimits.CheckCanvas(Canvas(60)));
        Assert.Equal(PackLimits.Names.Nodes, PackLimits.CheckCanvas(Canvas(61))?.Reason);
        Assert.Equal(PackLimits.Names.Canvas, PackLimits.CheckCanvas(new string(' ', 500 * 1024 + 1))?.Reason);
        Assert.Null(PackLimits.CheckCanvas("not json"));
    }

    [Fact]
    public void FR459_a_pipelines_yaml_is_at_most_500_KB_refused_on_save_and_a_diagnostic_when_compiled()
    {
        var tooLarge = PipelineYaml + "#" + new string('x', 500 * 1024);
        var pipeline = new UserPackPipeline("triage", "Triage", UserPackPipelineMode.Yaml, null, tooLarge);

        var (_, diagnostics) = Tevrin.Engine.Runtime.Packs.UserPackCompiler.CompilePipeline(Content, pipeline, null, Official);
        var saved = Tevrin.Engine.Runtime.Packs.UserPackComponentChecks.Pipeline("Triage", UserPackPipelineMode.Yaml, tooLarge);

        Assert.Null(PackLimits.CheckYaml(new string('x', 500 * 1024)));
        Assert.Equal(PackLimits.Names.Yaml, PackLimits.CheckYaml(new string('x', 500 * 1024 + 1))?.Reason);
        Assert.Equal(("DEF_USER_PACK_LIMIT", "$"), (Assert.Single(diagnostics).Code, diagnostics[0].Path));
        Assert.Equal((EngineErrorCodes.LimitExceeded, "yaml"), (saved?.Code, saved?.Field));
    }

    [Fact]
    public void FR452_4_103_a_rule_has_at_most_20_checks_and_20_examples()
    {
        Assert.Null(PackLimits.CheckRule(20, 20));
        Assert.Equal(PackLimits.Names.RuleChecks, PackLimits.CheckRule(21, 0)?.Reason);
        Assert.Equal(PackLimits.Names.RuleExamples, PackLimits.CheckRule(0, 21)?.Reason);
    }

    [Fact]
    public void FR452_4_103_the_fixture_pack_is_within_every_limit() => Assert.Empty(PackLimits.Check(Content));

    [Fact]
    public void FR452_4_103_a_whole_pack_reports_every_limit_it_is_over()
    {
        var agents = Enumerable.Range(0, 31).Select(i => Writer with { Key = $"agent-{i}" }).ToList();
        agents[0] = agents[0] with { Prompt = new string('p', 60_001) };
        var content = Content with
        {
            Agents = agents,
            SecretNames = [.. Enumerable.Range(0, 21).Select(i => $"S{i}")],
            Rules = [new UserPackRule("price-check", UserPackRuleType.Check, "Price", "{}", "[" + string.Join(',', Enumerable.Repeat("{}", 21)) + "]")],
        };

        var errors = PackLimits.Check(content);

        Assert.All(errors, e => Assert.Equal(EngineErrorCodes.LimitExceeded, e.Code));
        Assert.Equal(
            [PackLimits.Names.Agents, PackLimits.Names.Secrets, PackLimits.Names.Prompt, PackLimits.Names.RuleExamples],
            errors.Select(e => e.Reason));
        Assert.Equal("agents.agent-0.prompt", errors[2].Field);
    }
}
