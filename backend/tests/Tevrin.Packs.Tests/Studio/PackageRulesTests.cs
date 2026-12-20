using System.Text.Json.Nodes;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-404, §4.91: the package rules P1–P3, from the worked example. FR-621 (1.1.0): the <c>package-rules</c> rule
/// (the alias of <c>studio.package-rules</c>), run through <see cref="StudioRuleHarness"/>.</summary>
public class PackageRulesTests
{
    internal static IReadOnlyList<string> Check(string package) =>
        StudioRuleHarness.Check(StudioRules.PackageRules, package, new Dictionary<string, string>
        {
            [StudioArtifacts.ResearchNotes] = S.Notes,
            [StudioArtifacts.ChannelProfile] = S.ChannelProfile,
        });

    private static string With(string field, JsonNode value)
    {
        var json = JsonNode.Parse(S.Package(S.TitleV1))!;
        json[field] = value;
        return json.ToJsonString();
    }

    [Fact]
    public void FR404_P2_the_4_91_example_title_states_2_which_f1_doesnt()
    {
        Assert.Equal(["P2: title states \"2\", which isn't in its facts (f1)"], Check(S.Package(S.TitleUnsupported)));
    }

    [Fact]
    public void FR404_the_sample_variants_pass_except_the_short_title()
    {
        Assert.Empty(Check(S.Package(S.TitleV1)));
        Assert.Empty(Check(S.Package(S.TitleV2)));
        Assert.Empty(Check(S.Package(S.TitleV3)));
        Assert.Equal(["P1: title is 9 characters; write 20–70"], Check(S.Package(S.TitleTooShort)));
    }

    [Fact]
    public void FR404_P1_lengths_and_thumbnail_words()
    {
        Assert.Equal(["P1: title is 71 characters; write 20–70"], Check(S.Package(new string('a', 71))));
        Assert.Empty(Check(S.Package(new string('a', 70))));
        Assert.Equal(["P1: thumbnailText is 6 words; write 1–5"], Check(With("thumbnailText", "one two three four five six")));
        Assert.Equal(["P1: thumbnailBrief is 501 characters; write at most 500"], Check(With("thumbnailBrief", new string('b', 501))));
        Assert.Equal(["P1: description is 1001 characters; write at most 1,000"], Check(With("description", new string('d', 1001))));
    }

    [Fact]
    public void FR404_P2_numbers_in_thumbnail_text_and_description_unknown_fact_ids_and_the_window_exception()
    {
        Assert.Equal(["P2: thumbnailText states \"3\", which isn't in its facts (f1)"], Check(With("thumbnailText", "3 savings moves")));
        Assert.Empty(Check(With("description", "Over 12 months, inflation fell to 2.3% in April 2024.")));
        Assert.Equal(
            [
                "P2: factIds cites \"f7\", which isn't in the research notes",
                "P2: title states \"2.3\", which isn't in its facts (f7)",
                "P2: thumbnailText states \"2.3\", which isn't in its facts (f7)",
                "P2: description states \"2.3\", which isn't in its facts (f7)",
                "P2: description states \"2024\", which isn't in its facts (f7)",
            ],
            Check(With("factIds", new JsonArray("f7"))));
    }

    [Fact]
    public void FR404_P3_no_banned_phrase_in_any_field()
    {
        Assert.Equal(
            ["P3: description uses the banned phrase \"smash that like button\""],
            Check(With("description", "Inflation fell to 2.3%. SMASH THAT LIKE BUTTON.")));
    }
}
