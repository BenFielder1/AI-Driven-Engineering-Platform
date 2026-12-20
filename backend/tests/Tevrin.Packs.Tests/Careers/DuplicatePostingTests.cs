using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-382, §4.78: posting identity and the duplicate-posting veto. FR-621 (1.1.0): the veto is the
/// <c>duplicate-posting</c> rule (the alias of <c>careers.duplicate-posting</c>), run through <see cref="CareersRuleHarness"/>
/// over the same posting, job and history; the URL normalisation is the formula function <c>url_identity</c>.</summary>
public class DuplicatePostingTests
{
    private const string ExampleUrl = "https://www.Example.com/jobs/123/?utm_source=li&b=2&a=1#apply";

    private const string SameUrl = "https://example.com/jobs/123?a=1&b=2";

    private static readonly DateTimeOffset Start = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    private static readonly Guid Earlier = Guid.Parse("01900000-0000-7000-8000-000000000001");

    private static readonly Guid Current = Guid.Parse("01900000-0000-7000-8000-000000000009");

    /// <summary>Another run with a posting identity (its <c>job_posting</c>'s url).</summary>
    private sealed record PriorIdentity(Guid RunId, DateTimeOffset StartedAt, GenericRunStatus Status, string? Identity, bool Vetoed = false);

    /// <summary>The veto's findings for run <paramref name="runId"/> started at <paramref name="startedAt"/>, whose posting
    /// has the identity <paramref name="identity"/>, among <paramref name="others"/>.</summary>
    private static IReadOnlyList<string> Check(Guid runId, DateTimeOffset startedAt, string identity, bool allowDuplicate, IEnumerable<PriorIdentity> others)
    {
        static string Posting(string? url, bool allow = false) =>
            new JsonObject { ["text"] = "x", ["url"] = url, ["allowDuplicate"] = allow }.ToJsonString();

        var inputs = new FakeInputs(new() { [CareersArtifacts.JobPosting] = Posting(identity, allowDuplicate), [CareersArtifacts.Job] = CareersSamples.Job });
        var history = new PostingHistory(startedAt, [.. others.Select(o => new PriorPosting(o.RunId, o.StartedAt, o.Status, Posting(o.Identity), null) { Vetoed = o.Vetoed })]);
        var result = CareersRuleHarness.Guard(CareersRules.DuplicatePosting, inputs, new FakeHistory(history))
            .EvaluateAsync(CareersSamples.Guard(runId, "scout"), TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        return result.Reasons;
    }

    [Fact]
    public void FR382_worked_example_urls_have_the_same_identity()
    {
        Assert.Equal(FormulaText.UrlIdentity(SameUrl), FormulaText.UrlIdentity(ExampleUrl));
        Assert.Equal("https://example.com/jobs/123?a=1&b=2", FormulaText.UrlIdentity(ExampleUrl));
    }

    [Fact]
    public void FR382_normalisation_drops_tracking_parameters_ref_source_trk_and_keeps_the_rest_sorted()
    {
        Assert.Equal(
            "https://jobs.example.com/view?id=7&team=core",
            FormulaText.UrlIdentity("HTTPS://Jobs.Example.com/view/?team=core&ref=feed&source=x&trk=y&UTM_medium=z&id=7"));
        Assert.Equal("http://example.com:8080/a", FormulaText.UrlIdentity("http://www.example.com:8080/a/"));
        Assert.Equal("not a url", FormulaText.UrlIdentity("  not a url "));
    }

    [Fact]
    public async Task FR382_without_a_url_the_identity_is_company_and_title_from_the_job()
    {
        var ct = TestContext.Current.CancellationToken;
        var prior = new PostingHistory(Start, [new PriorPosting(Earlier, Start.AddDays(-1), GenericRunStatus.Completed, """{ "text": "z" }""", CareersSamples.Job)]);
        var trimmed = new FakeInputs(new() { [CareersArtifacts.JobPosting] = """{ "text": "x" }""", [CareersArtifacts.Job] = """{ "company": "  Initech ", "title": "Platform Engineer " }""" });
        var withUrl = new FakeInputs(new() { [CareersArtifacts.JobPosting] = CareersSamples.JobPosting, [CareersArtifacts.Job] = CareersSamples.Job });
        var blank = new FakeInputs(new() { [CareersArtifacts.JobPosting] = """{ "text": "x" }""", [CareersArtifacts.Job] = """{ "title": " " }""" });
        var blankHistory = new PostingHistory(Start, [new PriorPosting(Earlier, Start.AddDays(-1), GenericRunStatus.Completed, """{ "text": "z" }""", """{ "title": " " }""")]);

        // "initech|platform engineer" on both sides; a posting with a url is identified by it, not by the job; no url and no
        // company or title is no identity.
        Assert.Single((await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, trimmed, new FakeHistory(prior)).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct)).Reasons);
        Assert.Empty((await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, withUrl, new FakeHistory(prior)).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct)).Reasons);
        Assert.Empty((await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, blank, new FakeHistory(blankHistory)).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct)).Reasons);
    }

    [Fact]
    public void FR382_worked_example_vetoes_the_second_posting_naming_the_first_run()
    {
        var first = new PriorIdentity(Earlier, new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero), GenericRunStatus.Completed, ExampleUrl);

        var findings = Check(Current, Start, SameUrl, allowDuplicate: false, [first]);

        Assert.Equal([$"D1: same posting as run {Earlier} started 2026-11-20"], findings);
    }

    [Fact]
    public void FR382_allow_duplicate_continues()
    {
        var first = new PriorIdentity(Earlier, Start.AddDays(-1), GenericRunStatus.Completed, "x");

        Assert.Empty(Check(Current, Start, "x", allowDuplicate: true, [first]));
    }

    [Theory]
    [InlineData(GenericRunStatus.Completed, false, true)]
    [InlineData(GenericRunStatus.Completed, true, true)] // a run that ended vetoed
    [InlineData(GenericRunStatus.Failed, false, true)]
    [InlineData(GenericRunStatus.WaitingOnInput, false, true)]
    [InlineData(GenericRunStatus.Active, false, true)]
    [InlineData(GenericRunStatus.Cancelled, false, false)]
    public void FR382_every_non_cancelled_run_counts(GenericRunStatus status, bool vetoed, bool duplicate)
    {
        var other = new PriorIdentity(Earlier, Start.AddDays(-3), status, "x", vetoed);

        Assert.Equal(duplicate, Check(Current, Start, "x", false, [other]).Count == 1);
    }

    [Fact]
    public void FR382_the_window_is_180_days_before_this_run_and_later_runs_do_not_count()
    {
        PriorIdentity At(Guid id, DateTimeOffset at) => new(id, at, GenericRunStatus.Completed, "x");

        Assert.Single(Check(Current, Start, "x", false, [At(Earlier, Start.AddDays(-180))]));
        Assert.Empty(Check(Current, Start, "x", false, [At(Earlier, Start.AddDays(-180).AddSeconds(-1))]));
        Assert.Empty(Check(Current, Start, "x", false, [At(Guid.CreateVersion7(), Start.AddMinutes(1))]));
        Assert.Single(Check(Current, Start, "x", false, [At(Earlier, Start)]));
        Assert.Empty(Check(Earlier, Start, "x", false, [At(Current, Start)]));
        Assert.Empty(Check(Current, Start, "x", false, [At(Current, Start.AddDays(-1))]));
        Assert.Empty(Check(Current, Start, "y", false, [At(Earlier, Start.AddDays(-1))]));
    }

    [Fact]
    public async Task FR382_guard_reads_the_posting_job_and_history_from_the_host()
    {
        var ct = TestContext.Current.CancellationToken;
        var posting = """{ "text": "x", "url": "https://example.com/jobs/123?a=1&b=2" }""";
        var inputs = new FakeInputs(new() { [CareersArtifacts.JobPosting] = posting, [CareersArtifacts.Job] = CareersSamples.Job });
        var history = new PostingHistory(Start,
        [
            new PriorPosting(Earlier, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), GenericRunStatus.Completed, $$"""{ "text": "y", "url": "{{ExampleUrl}}" }""", null),
            new PriorPosting(Guid.CreateVersion7(), Start.AddDays(-2), GenericRunStatus.Failed, "not json", null),
        ]);

        var result = await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, inputs, new FakeHistory(history)).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct);

        Assert.False(result.Ok);
        Assert.Equal([$"D1: same posting as run {Earlier} started 2026-11-20"], result.Reasons);

        var allowed = new FakeInputs(new() { [CareersArtifacts.JobPosting] = """{ "text": "x", "url": "https://example.com/jobs/123", "allowDuplicate": true }""" });
        Assert.True((await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, allowed, new FakeHistory(history)).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct)).Ok);
    }

    [Fact]
    public async Task FR382_guard_matches_by_company_and_title_when_there_is_no_url()
    {
        var inputs = new FakeInputs(new() { [CareersArtifacts.JobPosting] = """{ "text": "x" }""", [CareersArtifacts.Job] = CareersSamples.Job });
        var history = new PostingHistory(Start, [new PriorPosting(Earlier, Start.AddDays(-10), GenericRunStatus.Completed, """{ "text": "z" }""", CareersSamples.Job)]);

        var result = await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, inputs, new FakeHistory(history))
            .EvaluateAsync(CareersSamples.Guard(Current, "scout"), TestContext.Current.CancellationToken);

        Assert.Single(result.Reasons);
    }

    [Fact]
    public async Task FR382_guard_fails_without_a_posting_or_history()
    {
        var ct = TestContext.Current.CancellationToken;
        var history = new FakeHistory(new PostingHistory(Start, []));

        Assert.False((await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, new FakeInputs([]), history).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct)).Ok);
        var inputs = new FakeInputs(new() { [CareersArtifacts.JobPosting] = CareersSamples.JobPosting });
        Assert.False((await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, inputs, new FakeHistory(null)).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct)).Ok);
        Assert.True((await CareersRuleHarness.Guard(CareersRules.DuplicatePosting, inputs, history).EvaluateAsync(CareersSamples.Guard(Current, "scout"), ct)).Ok);
    }
}
