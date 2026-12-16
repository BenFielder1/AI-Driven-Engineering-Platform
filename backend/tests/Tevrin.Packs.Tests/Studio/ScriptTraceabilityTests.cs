using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-402, §4.90: the script traceability rules S1–S6, from the worked example.</summary>
public class ScriptTraceabilityTests
{
    private static readonly ResearchNotes Notes = ResearchNotes.Read(S.Notes);

    private static readonly ChannelProfile Channel = ChannelProfile.Read(S.ChannelProfile);

    /// <summary>The sample brief targets 1 minute (0.8–1.2 at 150 wpm).</summary>
    private static readonly ContentBrief Brief = ContentBrief.Read(S.Brief());

    private static IReadOnlyList<string> Check(string script, ContentBrief? brief = null) =>
        ScriptTraceabilityRules.Check(Script.Read(script), Notes, Channel, brief ?? Brief);

    [Fact]
    public void FR402_S1_S3_the_4_90_attempt_1_is_rejected_by_the_guard()
    {
        Assert.Equal(
        [
            "S3: sections[0].lines[1] states \"2.1\", which isn't in its facts (f1)",
            "S1: sections[0].lines[2] is a claim with no fact ids",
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
        var eight = ContentBrief.Read(S.Brief()) with { TargetMinutes = null };
        var fits = Script.Read(S.Script(1230, S.Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1")));
        var tooLong = Script.Read(S.Script(1500, S.Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1")));

        Assert.Equal(1230, ScriptTraceabilityRules.Words(fits));
        Assert.Equal(8.2m, ScriptTraceabilityRules.Runtime(fits, Channel));
        Assert.Empty(ScriptTraceabilityRules.Check(fits, Notes, Channel, eight));

        Assert.Equal(1500, ScriptTraceabilityRules.Words(tooLong));
        Assert.Equal(["S5: runtime 10.0 min is outside 6.4–9.6"], ScriptTraceabilityRules.Check(tooLong, Notes, Channel, eight));
    }

    [Fact]
    public void FR402_S5_the_brief_target_wins_over_the_channel_default_and_the_defaults_are_150_wpm_and_8_minutes()
    {
        Assert.Equal(["S5: runtime 1.0 min is outside 6.4–9.6"], Check(S.ScriptFinal, Brief with { TargetMinutes = null }));
        Assert.Equal((150m, 8m), (ChannelProfile.Read("""{ "channelName": "c", "audience": "a" }""").WordsPerMinute, ChannelProfile.Default.DefaultMinutes));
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
        Assert.Equal(["12", "30", "5"], StudioText.Numbers("12 months, a 30-day window, 5 years").Select(n => n.Raw));
        Assert.Empty(StudioText.NumbersOutsideWindows("12 months, a 30-day window, 5 years, 2 weeks and a 3-week, 6-month or 10-year plan"));
        Assert.Equal(["2"], StudioText.NumbersOutsideWindows("2 years? No: 2 cuts").Select(n => n.Raw));
        Assert.Equal(["1"], StudioText.NumbersOutsideWindows("1 year").Select(n => n.Raw));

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
}
