using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-401, §4.89: the repeat-topic veto (V1) and the research grounding rules (R1–R4), from the worked examples.</summary>
public class GroundingTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    private static readonly ContentBrief Brief = ContentBrief.Read(S.Brief());

    private static PriorSlug Prior(int daysAgo, string title, GenericRunStatus status = GenericRunStatus.Completed, string? outcome = null) =>
        new(Guid.CreateVersion7(), Now.AddDays(-daysAgo).AddHours(-1), status, Now.AddDays(-daysAgo), outcome, StudioText.Slug(title));

    [Fact]
    public void FR401_V1_the_slug_example()
    {
        Assert.Equal("is-a-lifetime-isa-worth-it-in-2027", StudioText.Slug("Is a Lifetime ISA worth it in 2027?"));
        Assert.Equal("is-a-lifetime-isa-worth-it-in-2027", StudioText.Slug("is a lifetime ISA worth it in 2027"));
        Assert.Equal("a-b", StudioText.Slug("--A  &  b!!"));
    }

    [Fact]
    public void FR401_V1_a_topic_from_200_days_ago_is_a_repeat_naming_the_run_and_its_start_and_400_days_is_not()
    {
        var recent = Prior(200, "is a lifetime ISA worth it in 2027");
        var old = Prior(400, "Is a Lifetime ISA worth it in 2027?");

        var findings = RepeatTopicRules.Check(Guid.CreateVersion7(), Now, "Is a Lifetime ISA worth it in 2027?", allowRepeat: false, [recent, old]);

        var start = recent.StartedAt.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal([$"V1: same topic as run {recent.RunId} started {start}"], findings);
        Assert.Empty(RepeatTopicRules.Check(Guid.CreateVersion7(), Now, "Is a Lifetime ISA worth it in 2027?", allowRepeat: false, [old]));
    }

    [Fact]
    public void FR401_V1_allowRepeat_skips_it_and_only_completed_unvetoed_other_runs_count()
    {
        const string title = "Is a Lifetime ISA worth it in 2027?";
        var self = Prior(10, title);

        Assert.Empty(RepeatTopicRules.Check(Guid.CreateVersion7(), Now, title, allowRepeat: true, [Prior(200, title)]));
        Assert.Empty(RepeatTopicRules.Check(self.RunId, Now, title, allowRepeat: false, [self]));
        Assert.Empty(RepeatTopicRules.Check(Guid.CreateVersion7(), Now, title, allowRepeat: false,
        [
            Prior(20, title, GenericRunStatus.Active),
            Prior(30, title, GenericRunStatus.Failed),
            Prior(40, title, GenericRunStatus.Cancelled),
            Prior(50, title, outcome: OnVetoDefinition.Vetoed),
            Prior(60, "Something else entirely"),
        ]));
    }

    [Fact]
    public void FR401_R2_R3_the_4_89_attempt_1_is_rejected_and_attempt_2_passes()
    {
        var findings = ResearchGroundingRules.Check(ResearchNotes.Read(S.NotesAttemptOne), Brief);

        // f1's quote has 2.3 but not 2.1. It doesn't hold 2024 either, so the number rule reports that too.
        Assert.Equal(
        [
            "R3: f1 states \"2.1\", which isn't in its quote",
            "R3: f1 states \"2024\", which isn't in its quote",
            "R2: f2's quote isn't in source s1",
        ],
            findings);
        Assert.Empty(ResearchGroundingRules.Check(ResearchNotes.Read(S.Notes), Brief));
    }

    [Fact]
    public void FR401_R2_quotes_compare_after_normalising_whitespace_curly_quotes_dashes_and_case()
    {
        Assert.Equal("it's \"here\" - now", StudioText.Normalise("  It’s  “Here”\n— now "));

        var notes = Notes(S.Fact("f4", "Inflation fell to 2.3%", "s1", "UK  CPI\ninflation FELL to 2.3%"));
        Assert.Empty(ResearchGroundingRules.Check(notes, Brief));
    }

    [Fact]
    public void FR401_R1_ids_unique_f_numbers_and_3_to_60_facts()
    {
        Assert.Equal(["R1: there are 2 facts; give 3–60"], ResearchGroundingRules.Check(Notes(count: 2), Brief));
        Assert.Equal(["R1: there are 61 facts; give 3–60"], ResearchGroundingRules.Check(Notes(count: 61), Brief));

        var findings = ResearchGroundingRules.Check(
            Notes(S.Fact("fact-2", "Inflation fell to 2.3%", "s1", "inflation fell to 2.3%")),
            Brief);
        Assert.Equal(["R1: facts[3]'s id \"fact-2\" isn't of the form f1, f2, …"], findings);

        Assert.Contains("R1: id \"f1\" is used 2 times", ResearchGroundingRules.Check(Notes(S.Fact("f1", "Inflation fell to 2.3%", "s1", "inflation fell to 2.3%")), Brief));
    }

    [Fact]
    public void FR401_R2_R4_unknown_sources_quote_and_claim_lengths()
    {
        var findings = ResearchGroundingRules.Check(
            Notes(
                S.Fact("f8", "Rates were held", "s9", "held bank rate"),
                S.Fact("f9", "Rates were held", "s2", "held"),
                S.Fact("f10", new string('a', 401), "s2", "held Bank Rate"),
                S.Fact("f11", " ", "s2", "held Bank Rate")),
            Brief);

        Assert.Equal(
        [
            "R2: f8 cites source \"s9\", which isn't in the content brief",
            "R2: f9's quote is 4 characters; quote 10–500",
            "R4: f10's claim is 401 characters; write 1–400",
            "R4: f11's claim is 0 characters; write 1–400",
        ],
            findings);
    }

    /// <summary>The §4.89 grounded notes plus <paramref name="extra"/> facts.</summary>
    private static ResearchNotes Notes(params JsonObject[] extra) => Notes(-1, extra);

    private static ResearchNotes Notes(int count, params JsonObject[] extra)
    {
        var facts = count < 0
            ? ResearchNotes.Read(S.Notes).Facts.ToList()
            : [.. Enumerable.Range(1, count).Select(i => new ResearchFact($"f{i}", "Inflation fell to 2.3%", "s1", "inflation fell to 2.3%"))];
        facts.AddRange(extra.Select(e => new ResearchFact((string)e["id"]!, (string)e["claim"]!, (string)e["sourceId"]!, (string)e["quote"]!)));
        return new ResearchNotes(facts);
    }
}
