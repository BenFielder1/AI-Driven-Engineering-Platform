using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-401, §4.89: the repeat-topic veto (V1) and the research grounding rules (R1–R4), from the worked examples.
/// FR-621 (1.1.0): the <c>repeat-topic</c> and <c>research-grounding</c> rules, run through <see cref="StudioRuleHarness"/>
/// (the slug and normalisation are the formula functions <c>slug</c> and <c>normalise</c>); R1–R4 findings come check by
/// check, each in fact order.</summary>
public class GroundingTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Another run: its id, start, status, completion, outcome and topic's working title.</summary>
    private sealed record PriorSlug(Guid RunId, DateTimeOffset StartedAt, GenericRunStatus Status, DateTimeOffset? CompletedAt, string? Outcome, string Title);

    private static PriorSlug Prior(int daysAgo, string title, GenericRunStatus status = GenericRunStatus.Completed, string? outcome = null) =>
        new(Guid.CreateVersion7(), Now.AddDays(-daysAgo).AddHours(-1), status,
            status is GenericRunStatus.Completed or GenericRunStatus.Failed or GenericRunStatus.Cancelled ? Now.AddDays(-daysAgo) : null, outcome, title);

    private sealed class Inputs(string topic, string brief) : IStudioInputsSource
    {
        public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(artifactKey == StudioArtifacts.Topic ? topic : artifactKey == StudioArtifacts.ContentBrief ? brief : null);

        public Task<IReadOnlyList<ScriptWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScriptWarning>>([]);
    }

    private sealed class History(TopicHistory history) : ITopicHistorySource
    {
        public Task<TopicHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken) => Task.FromResult<TopicHistory?>(history);
    }

    /// <summary>The repeat veto's findings for run <paramref name="runId"/>, started <see cref="Now"/>, with
    /// <paramref name="title"/>, among <paramref name="others"/>.</summary>
    private static IReadOnlyList<string> Repeats(Guid runId, string title, bool allowRepeat, IEnumerable<PriorSlug> others)
    {
        var history = new TopicHistory(Now, [.. others.Select(o => new PriorTopic(o.RunId, o.StartedAt, o.Status, o.CompletedAt, o.Outcome, S.Topic(o.Title)))]);
        var context = new GuardContext(runId, Guid.CreateVersion7(), "scout", ApprovalMode.Advisory, FactBag.Empty);
        return StudioRuleHarness.Guard(StudioRules.RepeatTopic, new Inputs(S.Topic(title), S.Brief(allowRepeat)), new History(history))
            .EvaluateAsync(context, TestContext.Current.CancellationToken).GetAwaiter().GetResult().Reasons;
    }

    private static IReadOnlyList<string> Ground(string notes) =>
        StudioRuleHarness.Check(StudioRules.ResearchGrounding, notes, new Dictionary<string, string> { [StudioArtifacts.ContentBrief] = S.Brief() });

    [Fact]
    public void FR401_V1_the_slug_example()
    {
        Assert.Equal("is-a-lifetime-isa-worth-it-in-2027", FormulaText.Slug("Is a Lifetime ISA worth it in 2027?"));
        Assert.Equal("is-a-lifetime-isa-worth-it-in-2027", FormulaText.Slug("is a lifetime ISA worth it in 2027"));
        Assert.Equal("a-b", FormulaText.Slug("--A  &  b!!"));
    }

    [Fact]
    public void FR401_V1_a_topic_from_200_days_ago_is_a_repeat_naming_the_run_and_its_start_and_400_days_is_not()
    {
        var recent = Prior(200, "is a lifetime ISA worth it in 2027");
        var old = Prior(400, "Is a Lifetime ISA worth it in 2027?");

        var findings = Repeats(Guid.CreateVersion7(), "Is a Lifetime ISA worth it in 2027?", allowRepeat: false, [recent, old]);

        var start = recent.StartedAt.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal([$"V1: same topic as run {recent.RunId} started {start}"], findings);
        Assert.Empty(Repeats(Guid.CreateVersion7(), "Is a Lifetime ISA worth it in 2027?", allowRepeat: false, [old]));
    }

    [Fact]
    public void FR401_V1_allowRepeat_skips_it_and_only_completed_unvetoed_other_runs_count()
    {
        const string title = "Is a Lifetime ISA worth it in 2027?";
        var self = Prior(10, title);

        Assert.Empty(Repeats(Guid.CreateVersion7(), title, allowRepeat: true, [Prior(200, title)]));
        Assert.Empty(Repeats(self.RunId, title, allowRepeat: false, [self]));
        Assert.Empty(Repeats(Guid.CreateVersion7(), title, allowRepeat: false,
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
        var findings = Ground(S.NotesAttemptOne);

        // f1's quote has 2.3 but not 2.1. It doesn't hold 2024 either, so the number rule reports that too. FR-621: check
        // order (R2 before R3), not fact order.
        Assert.Equal(
        [
            "R2: f2's quote isn't in source s1",
            "R3: f1 states \"2.1\", which isn't in its quote",
            "R3: f1 states \"2024\", which isn't in its quote",
        ],
            findings);
        Assert.Empty(Ground(S.Notes));
    }

    [Fact]
    public void FR401_R2_quotes_compare_after_normalising_whitespace_curly_quotes_dashes_and_case()
    {
        Assert.Equal("it's \"here\" - now", FormulaText.Normalise("  It’s  “Here”\n— now "));

        var notes = Notes(S.Fact("f4", "Inflation fell to 2.3%", "s1", "UK  CPI\ninflation FELL to 2.3%"));
        Assert.Empty(Ground(notes));
    }

    [Fact]
    public void FR401_R1_ids_unique_f_numbers_and_3_to_60_facts()
    {
        Assert.Equal(["R1: there are 2 facts; give 3–60"], Ground(Notes(count: 2)));
        Assert.Equal(["R1: there are 61 facts; give 3–60"], Ground(Notes(count: 61)));

        var findings = Ground(Notes(S.Fact("fact-2", "Inflation fell to 2.3%", "s1", "inflation fell to 2.3%")));
        Assert.Equal(["R1: facts[3]'s id \"fact-2\" isn't of the form f1, f2, …"], findings);

        Assert.Contains("R1: id \"f1\" is used 2 times", Ground(Notes(S.Fact("f1", "Inflation fell to 2.3%", "s1", "inflation fell to 2.3%"))));
    }

    [Fact]
    public void FR401_R2_R4_unknown_sources_quote_and_claim_lengths()
    {
        var findings = Ground(
            Notes(
                S.Fact("f8", "Rates were held", "s9", "held bank rate"),
                S.Fact("f9", "Rates were held", "s2", "held"),
                S.Fact("f10", new string('a', 401), "s2", "held Bank Rate"),
                S.Fact("f11", " ", "s2", "held Bank Rate")));

        Assert.Equal(
        [
            "R2: f8 cites source \"s9\", which isn't in the content brief",
            "R2: f9's quote is 4 characters; quote 10–500",
            "R4: f10's claim is 401 characters; write 1–400",
            "R4: f11's claim is 0 characters; write 1–400",
        ],
            findings);
    }

    /// <summary>The §4.89 grounded notes plus <paramref name="extra"/> facts (JSON).</summary>
    private static string Notes(params JsonObject[] extra) => Notes(-1, extra);

    private static string Notes(int count, params JsonObject[] extra)
    {
        var facts = count < 0
            ? JsonNode.Parse(S.Notes)!["facts"]!.AsArray().Select(f => f!.DeepClone()).ToList()
            : [.. Enumerable.Range(1, count).Select(i => (JsonNode)S.Fact($"f{i}", "Inflation fell to 2.3%", "s1", "inflation fell to 2.3%"))];
        facts.AddRange(extra);
        return new JsonObject { ["facts"] = new JsonArray([.. facts]) }.ToJsonString();
    }
}
