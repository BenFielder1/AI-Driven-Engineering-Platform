using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-389, FR-390, §4.84: <c>careers.track</c> and <c>careers.digest-stats</c>, with the §4.84 worked example. FR-518:
/// <c>careers.track</c> is the <c>track</c> rule now, invoked through <see cref="CareersRuleHarness"/>.</summary>
public class TrackAndDigestTests
{
    private static readonly Guid RunId = Guid.Parse("01900000-0000-7000-8000-0000000000aa");

    private static FakeInputs Inputs(string submission) => new(new()
    {
        [CareersArtifacts.Job] = CareersSamples.Job,
        [CareersArtifacts.Fit] = CareersSamples.Fit,
        [CareersArtifacts.JobPosting] = CareersSamples.JobPosting,
        [CareersArtifacts.Submission] = submission,
    });

    [Fact]
    public async Task FR389_a_sent_submission_is_recorded_as_applied()
    {
        var result = await CareersRuleHarness.Handler(CareersRules.Track, Inputs("""{ "status": "sent", "sentAt": "2026-12-01T10:00:00Z", "channel": "portal" }"""))
            .ExecuteAsync(CareersSamples.Handler(RunId, "track"), TestContext.Current.CancellationToken);

        Assert.Equal(StageHandlerOutcome.Completed, result.Outcome);
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse($$"""
                { "status": "applied", "company": "Initech", "title": "Platform Engineer", "url": "https://www.Initech.example/jobs/42/?utm_source=li#apply",
                  "fitScore": 94, "band": "strong", "sentAt": "2026-12-01T10:00:00Z", "channel": "portal", "runId": "{{RunId}}" }
                """),
            JsonNode.Parse(result.Output!)), result.Output);
    }

    [Fact]
    public async Task FR389_a_not_sent_submission_is_recorded_as_not_sent_without_a_sent_time()
    {
        var result = await CareersRuleHarness.Handler(CareersRules.Track, Inputs("""{ "status": "not_sent", "sentAt": "2026-12-01T10:00:00Z", "notes": "role filled" }"""))
            .ExecuteAsync(CareersSamples.Handler(RunId, "track"), TestContext.Current.CancellationToken);

        var record = JsonNode.Parse(result.Output!)!.AsObject();
        Assert.Equal("not_sent", (string?)record["status"]);
        Assert.False(record.ContainsKey("sentAt"));
        Assert.Equal("role filled", (string?)record["notes"]);
    }

    [Fact]
    public async Task FR389_track_fails_without_a_submission_or_with_a_sent_one_lacking_its_time()
    {
        var ct = TestContext.Current.CancellationToken;
        var noSubmission = new FakeInputs(new() { [CareersArtifacts.Job] = CareersSamples.Job, [CareersArtifacts.Fit] = CareersSamples.Fit });

        Assert.Equal(StageHandlerOutcome.Failed, (await CareersRuleHarness.Handler(CareersRules.Track, noSubmission).ExecuteAsync(CareersSamples.Handler(RunId, "track"), ct)).Outcome);
        Assert.Equal(StageHandlerOutcome.Failed, (await CareersRuleHarness.Handler(CareersRules.Track, Inputs("""{ "status": "sent" }""")).ExecuteAsync(CareersSamples.Handler(RunId, "track"), ct)).Outcome);
        Assert.Equal(StageHandlerOutcome.Failed, (await CareersRuleHarness.Handler(CareersRules.Track, Inputs("""{ "status": "maybe" }""")).ExecuteAsync(CareersSamples.Handler(RunId, "track"), ct)).Outcome);
    }

    private static readonly DateTimeOffset StageTime = new(2026, 12, 28, 8, 0, 0, TimeSpan.Zero);

    private static RunOutcome Outcome(string metric, double value, double prediction) =>
        new(metric, value, prediction, Math.Round((prediction - value) * (prediction - value), 4), StageTime.AddDays(-1));

    private static AggregateItem Item(string runStart, string status, string company, int fit, string? sentAt, params RunOutcome[] outcomes)
    {
        var sent = sentAt is null ? string.Empty : $", \"sentAt\": \"{sentAt}\"";
        return new AggregateItem(
            runStart,
            $$"""{ "status": "{{status}}", "company": "{{company}}", "title": "Engineer", "fitScore": {{fit}}, "band": "good"{{sent}}, "runId": "{{Guid.CreateVersion7()}}" }""")
        {
            Outcomes = outcomes,
        };
    }

    /// <summary>§4.84's records A–E (newest completion first, as the from_runs list gives them).</summary>
    private static IReadOnlyList<AggregateItem> WorkedRecords() =>
    [
        Item("2026-12-19T09:00:00Z", "applied", "C", 65, "2026-12-20T09:00:00Z"),
        Item("2026-12-10T09:00:00Z", "not_sent", "E", 62, null),
        Item("2026-12-01T09:00:00Z", "applied", "B", 70, "2026-12-02T09:00:00Z", Outcome("interview", 0, 0.6)),
        Item("2026-11-30T09:00:00Z", "applied", "A", 80, "2026-12-01T09:00:00Z", Outcome("interview", 1, 0.7)),
        Item("2026-11-29T09:00:00Z", "applied", "D", 90, "2026-11-30T09:00:00Z", Outcome("interview", 1, 0.8), Outcome("offer", 1, 0.3)),
    ];

    [Fact]
    public void FR390_worked_example_statuses()
    {
        var statuses = WorkedRecords().Select(DigestRecord.Read).ToDictionary(r => r.Company, r => DigestStatsRules.Status(r, StageTime));

        Assert.Equal(
            new Dictionary<string, string> { ["A"] = "interviewing", ["B"] = "rejected", ["C"] = "applied", ["D"] = "offer", ["E"] = "not_sent" },
            statuses);
    }

    [Fact]
    public void FR390_no_response_starts_21_days_after_sending()
    {
        DigestRecord Sent(DateTimeOffset at) => DigestRecord.Read(Item("2026-11-01T00:00:00Z", "applied", "X", 70, at.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));

        Assert.Equal("no_response", DigestStatsRules.Status(Sent(StageTime.AddDays(-21)), StageTime));
        Assert.Equal("applied", DigestStatsRules.Status(Sent(StageTime.AddDays(-21).AddMinutes(1)), StageTime));
    }

    [Fact]
    public async Task FR390_worked_example_digest_stats_equal_the_expected_json()
    {
        var input = new RunsInputDefinition(CareersPack.ApplicationPipelineId, CareersArtifacts.ApplicationRecord, "30d") { WithOutcomes = true };
        var facts = FactBag.Empty.With(new RunsInputFact([new RunsInputList(input, "APPLICATION_RECORD_RUNS", WorkedRecords())]));
        var handler = new DigestStatsHandler(new FixedTime(StageTime));

        var result = await handler.ExecuteAsync(CareersSamples.Handler(Guid.CreateVersion7(), "stats", facts), TestContext.Current.CancellationToken);

        Assert.Equal(StageHandlerOutcome.Completed, result.Outcome);
        var expected = JsonNode.Parse("""
            {
              "windowDays": 30,
              "counts": { "applied": 1, "no_response": 0, "interviewing": 1, "rejected": 1, "offer": 1, "not_sent": 1 },
              "sent": 4,
              "responseRate": 0.75,
              "meanFit": 76.25,
              "meanFitInterviewed": 85,
              "brier": { "interview": 0.1633 },
              "applications": [
                { "company": "C", "title": "Engineer", "status": "applied", "fitScore": 65, "sentAt": "2026-12-20T09:00:00Z" },
                { "company": "E", "title": "Engineer", "status": "not_sent", "fitScore": 62, "sentAt": null },
                { "company": "B", "title": "Engineer", "status": "rejected", "fitScore": 70, "sentAt": "2026-12-02T09:00:00Z" },
                { "company": "A", "title": "Engineer", "status": "interviewing", "fitScore": 80, "sentAt": "2026-12-01T09:00:00Z" },
                { "company": "D", "title": "Engineer", "status": "offer", "fitScore": 90, "sentAt": "2026-11-30T09:00:00Z" }
              ]
            }
            """);
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(result.Output!)), result.Output);
    }

    [Fact]
    public void FR390_nothing_sent_gives_rate_0_and_null_means()
    {
        var stats = JsonNode.Parse(DigestStatsRules.Compute([DigestRecord.Read(Item("2026-12-01T00:00:00Z", "not_sent", "E", 62, null))], 30, StageTime))!;

        Assert.Equal(0, (int)stats["sent"]!);
        Assert.Equal(0, (double)stats["responseRate"]!);
        Assert.Null(stats["meanFit"]);
        Assert.Null(stats["meanFitInterviewed"]);
        Assert.Null(stats["brier"]!["interview"]);
    }

    [Fact]
    public async Task FR390_digest_stats_fails_without_the_from_runs_list()
    {
        var result = await new DigestStatsHandler(new FixedTime(StageTime))
            .ExecuteAsync(CareersSamples.Handler(Guid.CreateVersion7(), "stats"), TestContext.Current.CancellationToken);

        Assert.Equal(StageHandlerOutcome.Failed, result.Outcome);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
