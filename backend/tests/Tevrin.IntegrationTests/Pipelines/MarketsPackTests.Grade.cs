using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.MarketData.Alpaca;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Markets;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-426, FR-427, FR-429: the daily grade, the 32-day post-mortem and its feedback, a vetoed run's follow-ups,
/// and keys that never reach the log.</summary>
public sealed partial class MarketsPackTests
{
    /// <summary>Runs every follow-up job due by <paramref name="day"/> days after <see cref="S.Start"/>.</summary>
    private static async Task RunDueAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, TriggerClock clock, int day)
    {
        var now = S.Start.AddDays(day);
        clock.Set(now);
        foreach (var job in (await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id)).Where(j => j.RunAfter <= now))
        {
            await AgentJobs.RunAsync(app, job);
        }
    }

    /// <summary>Every score of the run (superseded too), in the declared metric order.</summary>
    private static async Task<List<OutcomeScore>> AllScoresAsync(WebApplicationFactory<Program> app, Guid runId) =>
        [.. (await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().Where(s => s.PipelineRunId == runId).ToListAsync(Ct)))
            .OrderBy(s => MarketsMetrics.All.ToList().IndexOf(s.Metric)).ThenBy(s => s.CreatedAt)];

    /// <summary>§4.100's example, one bar per weekday: 1.5 at bar 1 (day 1), −2.8 at bar 5 (day 7) and 8.0 with
    /// <c>direction_20d</c> 0.1225 at bar 20 (day 28), each once; the weekend checks (days 5 and 6) record nothing.</summary>
    [Fact]
    public async Task FR426_the_example_records_each_return_once_as_reached_then_direction_and_completes()
    {
        var prices = new FakePriceHistory();
        var clock = new TriggerClock(S.Start);
        await using var app = App(new Script(), prices, clock);
        using var fixture = await DeskAsync(app);
        var runId = await RunAsync(app, fixture);
        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, runId)).Status);

        var recordedBy = new Dictionary<int, int>();
        for (var day = 1; day <= 28; day++)
        {
            await RunDueAsync(app, fixture, clock, day);
            recordedBy[day] = (await AllScoresAsync(app, runId)).Count;
        }

        var scores = await AllScoresAsync(app, runId);
        Assert.All(scores, s => Assert.Equal(("stage:grade", (DateTimeOffset?)null), (s.Source, s.SupersededAt)));
        Assert.Equal(
            [(MarketsMetrics.Return1d, 1.5), (MarketsMetrics.Return5d, -2.8), (MarketsMetrics.Return20d, 8.0), (MarketsMetrics.Direction20d, 1.0)],
            scores.Select(s => (s.Metric, s.Value)));
        Assert.Equal(0.1225, Math.Round(scores.Single(s => s.Metric == MarketsMetrics.Direction20d).Score, 6));
        Assert.Equal((1, 1, 1, 2, 2, 4), (recordedBy[1], recordedBy[5], recordedBy[6], recordedBy[7], recordedBy[27], recordedBy[28]));

        var checks = await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == "grade").OrderBy(e => e.EnteredAt).ToListAsync(Ct));
        Assert.Equal([.. Enumerable.Repeat("waiting", 27), "completed"], checks.Select(e => e.Outcome));
        Assert.DoesNotContain(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id), j => j.Payload.Contains("\"grade\"", StringComparison.Ordinal));

        // One bars request per check (SPEC §8): one asset and one bars request at snapshot, then 28.
        Assert.Equal(30, prices.Requests.Count);
    }

    [Fact]
    public async Task FR427_the_32_day_post_mortem_writes_two_bull_lessons_and_the_next_runs_bull_prompt_holds_them()
    {
        var prices = new FakePriceHistory();
        var clock = new TriggerClock(S.Start);
        var script = new Script();
        await using var app = App(script, prices, clock);
        using var fixture = await DeskAsync(app);
        var runId = await RunAsync(app, fixture);
        for (var day = 1; day <= 32; day++)
        {
            await RunDueAsync(app, fixture, clock, day);
        }

        var postmortem = Assert.Single(script.PostMortem.Prompts);
        Assert.Contains("\"barsAfterEntry\":20", postmortem, StringComparison.Ordinal);
        Assert.Contains("return_20d: 8", postmortem, StringComparison.Ordinal);
        Assert.Contains(S.BullThesis, postmortem, StringComparison.Ordinal);
        Assert.Contains("\"entryClose\":100", postmortem, StringComparison.Ordinal);
        var feedback = await ProjectApi.WithDbAsync(app, db => db.AgentFeedback.AsNoTracking()
            .Where(f => f.RunId == runId && f.PipelineId == Pipeline).ToListAsync(Ct));
        Assert.Equal(S.BullLessons.Order(StringComparer.Ordinal), feedback.Where(f => f.AgentKey == MarketsAgents.BullAnalyst).Select(f => f.Text).Order(StringComparer.Ordinal));
        Assert.Single(feedback, f => f.AgentKey == MarketsAgents.BearAnalyst);
        Assert.DoesNotContain(feedback, f => f.AgentKey == MarketsAgents.PortfolioManager);

        // The next run (on the same history) injects the lessons into the bull's prompt. The clock has moved 32 days,
        // past the sign-in session's lifetime, so the contributor signs in again first.
        prices.Bars = (_, _) => S.History;
        using var contributor = await ApiSession.LoginAsync(app, fixture.Contributor.User!.Email);
        await RunAsync(app, fixture with { Contributor = contributor });
        var next = script.Bull.Prompts[^1];
        Assert.All(S.BullLessons, lesson => Assert.Contains(lesson, next, StringComparison.Ordinal));
    }

    /// <summary>D-0.9.0-30: a run vetoed at <c>snapshot</c> schedules no follow-ups, so no grade check (and no price
    /// request) and no post-mortem LLM call ever runs on it (§3.8: no agent runs).</summary>
    [Fact]
    public async Task FR426_FR427_a_vetoed_run_gets_no_grade_check_and_no_post_mortem()
    {
        var prices = new FakePriceHistory();
        var clock = new TriggerClock(S.Start);
        var script = new Script();
        await using var app = App(script, prices, clock);
        using var fixture = await DeskAsync(app);
        var runId = await RunAsync(app, fixture, request: S.Request("GME"));
        Assert.Equal("vetoed", (await RowAsync(app, runId)).Outcome);
        var requests = prices.Requests.Count;

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        await RunDueAsync(app, fixture, clock, 32);

        Assert.Equal(requests, prices.Requests.Count);
        Assert.Empty(script.Prompts);
        Assert.Empty(await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && (e.StageId == "grade" || e.StageId == "postmortem")).ToListAsync(Ct)));
        Assert.Empty(await ProjectApi.WithDbAsync(app, db => db.AgentFeedback.AsNoTracking().Where(f => f.RunId == runId).ToListAsync(Ct)));
    }

    /// <summary>FR-429: a run with keys configured (the real adapter over a fake Alpaca host) logs neither key value.</summary>
    [Fact]
    public async Task FR429_with_keys_configured_the_api_log_never_holds_the_key_values()
    {
        const string KeyId = "PKINTEGRATION0KEY0ID42";
        const string Secret = "integrationSECRETvalue0123456789xyz";
        var alpaca = new FakeAlpacaHost();
        await using var app = AgentJobs.WithResponders(factory, new Script().All).WithWebHostBuilder(b =>
        {
            b.UseSetting("MarketData:Alpaca:KeyId", KeyId);
            b.UseSetting("MarketData:Alpaca:SecretKey", Secret);
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(new TriggerClock(S.Start));
                s.AddHttpClient(AlpacaPriceHistorySource.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => alpaca);
            });
        });
        using var fixture = await DeskAsync(app);

        var runId = await RunAsync(app, fixture);

        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, runId)).Status);
        Assert.Contains(alpaca.Keys, k => k == (KeyId, Secret));
        Assert.NotEmpty(factory.Logs.Entries);
        Assert.DoesNotContain(factory.Logs.Entries, e => e.AllText.Contains(KeyId, StringComparison.Ordinal) || e.AllText.Contains(Secret, StringComparison.Ordinal));
        var stored = await ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking().Where(a => a.PipelineRunId == runId).Select(a => a.Content).ToListAsync(Ct));
        Assert.DoesNotContain(stored, c => c.Contains(KeyId, StringComparison.Ordinal) || c.Contains(Secret, StringComparison.Ordinal));
    }

    /// <summary>Alpaca's asset and bars endpoints, answered from the samples, recording the key headers it received.</summary>
    private sealed class FakeAlpacaHost : HttpMessageHandler
    {
        public ConcurrentQueue<(string, string)> Keys { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Keys.Enqueue((request.Headers.GetValues(AlpacaPriceHistorySource.KeyIdHeader).Single(), request.Headers.GetValues(AlpacaPriceHistorySource.SecretKeyHeader).Single()));
            var path = request.RequestUri!.AbsolutePath;
            var body = path.EndsWith("/bars", StringComparison.Ordinal)
                ? "{\"bars\":[" + string.Join(',', S.History.Select(b => string.Create(CultureInfo.InvariantCulture,
                    $"{{\"t\":\"{b.Date:yyyy-MM-dd}T05:00:00Z\",\"o\":{b.Open},\"h\":{b.High},\"l\":{b.Low},\"c\":{b.Close},\"v\":{b.Volume}}}"))) + "],\"symbol\":\"NVDA\",\"next_page_token\":null}"
                : """{"class":"us_equity","exchange":"NASDAQ","symbol":"NVDA","name":"NVIDIA Corporation Common Stock","status":"active","tradable":true}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
