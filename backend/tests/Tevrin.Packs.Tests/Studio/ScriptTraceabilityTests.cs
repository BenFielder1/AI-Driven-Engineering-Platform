using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Formulas;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-402, §4.90: the script traceability rules S1–S6, from the worked example. FR-621 (1.1.0): the
/// <c>script-traceability</c> rule (the alias of <c>studio.script-traceability</c>), run through
/// <see cref="StudioRuleHarness"/>; findings come check by check (S1 … S6), each in line order.</summary>
public class ScriptTraceabilityTests
{
    /// <summary>The sample brief targets 1 minute (0.8–1.2 at 150 wpm).</summary>
    private static readonly string Brief = S.Brief();

    /// <summary>The sample brief without a target (so the channel's 8 minutes apply).</summary>
    private static string NoTarget()
    {
        var json = JsonNode.Parse(S.Brief())!.AsObject();
        json.Remove("targetMinutes");
        return json.ToJsonString();
    }

    private static IReadOnlyList<string> Check(string script, string? brief = null) =>
        StudioRuleHarness.Check(StudioRules.ScriptTraceability, script, new Dictionary<string, string>
        {
            [StudioArtifacts.ResearchNotes] = S.Notes,
            [StudioArtifacts.ChannelProfile] = S.ChannelProfile,
            [StudioArtifacts.ContentBrief] = brief ?? Brief,
        });

    private static int Words(string script) => Script.Read(script).SpokenTexts().Sum(t => FormulaText.Words(t));

    [Fact]
    public void FR402_S1_S3_the_4_90_attempt_1_is_rejected_by_the_guard()
    {
        // FR-621: check order (S1 before S3), not line order.
        Assert.Equal(
        [
            "S1: sections[0].lines[2] is a claim with no fact ids",
            "S3: sections[0].lines[1] states \"2.1\", which isn't in its facts (f1)",
        ],
            Check(S.ScriptAttemptOne));
    }

    [Fact]
    public void FR402_the_4_90_attempts_2_and_3_pass_the_guard_attempt_2_is_the_fact_checkers_to_reject()
    {
        Assert.Empty(Check(S.ScriptAttemptTwo));
        Assert.Empty(Check(S.ScriptFinal));
        Assert.Equal(ScriptLine.Claim, Script.Read(S.ScriptAttemptTwo).Sections[0].Lines[2].Kind);
        Assert.Equal("opinion", Script.Read(S.ScriptFinal).Sections[0].Lines[2].Kind);
    }

    [Fact]
    public void FR402_S5_1230_words_at_150_wpm_is_inside_a_target_of_8_and_1500_words_is_outside()
    {
        var eight = NoTarget();
        var fits = S.Script(1230, S.Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1"));
        var tooLong = S.Script(1500, S.Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1"));

        Assert.Equal(1230, Words(fits));
        Assert.Equal(8.2m, Words(fits) / ChannelProfile.Read(S.ChannelProfile).WordsPerMinute);
        Assert.Empty(Check(fits, eight));

        Assert.Equal(1500, Words(tooLong));
        Assert.Equal(["S5: runtime 10.0 min is outside 6.4–9.6"], Check(tooLong, eight));
    }

    [Fact]
    public void FR402_S5_the_brief_target_wins_over_the_channel_default_and_the_defaults_are_150_wpm_and_8_minutes()
    {
        Assert.Equal(["S5: runtime 1.0 min is outside 6.4–9.6"], Check(S.ScriptFinal, NoTarget()));
        Assert.Equal((150m, 8m), (ChannelProfile.Read("""{ "channelName": "c", "audience": "a" }""").WordsPerMinute, ChannelProfile.Default.DefaultMinutes));

        // Without words per minute or a default length, the rule applies 150 and 8 too: 1,230 words are 8.2 minutes.
        var bare = StudioRuleHarness.Check(StudioRules.ScriptTraceability, S.Script(1230, S.Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1")),
            new Dictionary<string, string>
            {
                [StudioArtifacts.ResearchNotes] = S.Notes,
                [StudioArtifacts.ChannelProfile] = """{ "channelName": "c", "audience": "a" }""",
                [StudioArtifacts.ContentBrief] = NoTarget(),
            });
        Assert.Empty(bare);
    }

    [Fact]
    public void FR402_S2_unknown_fact_ids_and_S4_numbers_outside_claims()
    {
        var findings = Check(S.Script(
            150,
            S.Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1", "f9"),
            S.Line("opinion", "I think 3 cuts are coming."),
            S.Line("transition", "Over the next 12 months, here is the picture.")));

        Assert.Equal(
        [
            "S2: sections[0].lines[0] cites \"f9\", which isn't in the research notes",
            "S4: sections[0].lines[1] (opinion) states \"3\"; a figure must be a cited claim",
        ],
            findings);
    }

    [Fact]
    public void FR402_S3_S4_window_lengths_are_ignored()
    {
        Assert.Equal([12m, 30m, 5m], FormulaText.Numbers("12 months, a 30-day window, 5 years").Select(n => n.Value));
        Assert.Empty(FormulaText.Numbers("12 months, a 30-day window, 5 years, 2 weeks and a 3-week, 6-month or 10-year plan", skipWindows: true));
        Assert.Equal([2m], FormulaText.Numbers("2 years? No: 2 cuts", skipWindows: true).Select(n => n.Value));
        Assert.Equal([1m], FormulaText.Numbers("1 year", skipWindows: true).Select(n => n.Value));

        Assert.Empty(Check(S.Script(
            150,
            S.Line("claim", "UK inflation fell to 2.3% in April 2024, the lowest in 3 years.", "f1"),
            S.Line("cta", "Check back in 30 days."))));
    }

    [Fact]
    public void FR402_S6_banned_phrases_are_found_case_insensitively_and_the_outro_cites_when_it_states_a_number()
    {
        var script = S.Script(150, S.Line("cta", "Smash That Like Button if this helped."));
        Assert.Equal(["S6: sections[0].lines[0] uses the banned phrase \"smash that like button\""], Check(script));

        // The outro is a claim when it cites facts (S3), and a cta when it cites none (S4).
        var json = System.Text.Json.Nodes.JsonNode.Parse(S.ScriptFinal)!;
        json["outro"]!["text"] = "Remember: 2.3% in April 2024, and 4% next.";
        Assert.Equal(["S4: outro (cta) states \"2.3\"; a figure must be a cited claim"], Check(json.ToJsonString()));
        json["outro"]!["factIds"] = new System.Text.Json.Nodes.JsonArray("f1");
        Assert.Equal(["S3: outro states \"4\", which isn't in its facts (f1)"], Check(json.ToJsonString()));
    }

    [Fact]
    public void FR402_FR621_a_long_script_within_the_schema_fits_the_step_budget()
    {
        // §4.130: the check rule's budget is 1,000,000 steps. 30 sections of 20 claim lines, each citing 3 of 100 facts.
        var facts = new JsonArray([.. Enumerable.Range(1, 100).Select(i => (JsonNode)S.Fact($"f{i}", $"In 2024 the rate was {i}.5%", "s1", "inflation fell to 2.3%"))]);
        var sections = new JsonArray([.. Enumerable.Range(0, 30).Select(i => (JsonNode)new JsonObject
        {
            ["id"] = $"s{i}",
            ["heading"] = $"Part {i}",
            ["lines"] = new JsonArray([.. Enumerable.Range(0, 20).Select(j => (JsonNode)S.Line("claim", $"In 2024 the rate was {(j % 100) + 1}.5%, then {((j + 1) % 100) + 1}.5%.", $"f{(j % 100) + 1}", $"f{((j + 1) % 100) + 1}", $"f{((j + 2) % 100) + 1}"))]),
        })]);
        var script = new JsonObject
        {
            ["hook"] = new JsonObject { ["text"] = "In 2024 the rate was 1.5%.", ["factIds"] = new JsonArray("f1") },
            ["sections"] = sections,
            ["outro"] = new JsonObject { ["text"] = "Bye.", ["factIds"] = new JsonArray() },
        }.ToJsonString();

        var findings = StudioRuleHarness.Check(StudioRules.ScriptTraceability, script, new Dictionary<string, string>
        {
            [StudioArtifacts.ResearchNotes] = new JsonObject { ["facts"] = facts }.ToJsonString(),
            [StudioArtifacts.ChannelProfile] = S.ChannelProfile,
            [StudioArtifacts.ContentBrief] = NoTarget(),
        });

        Assert.DoesNotContain(findings, f => f.Contains("FORMULA", StringComparison.Ordinal) || f.Contains("budget", StringComparison.OrdinalIgnoreCase));
    }
}
