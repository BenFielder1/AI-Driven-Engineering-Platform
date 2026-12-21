using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Forecasting;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-407: a fake Polymarket (no test calls it): it answers <see cref="Read"/> and records requests, both as the
/// market source the resolve check reads and (FR-621, 1.1.0) as the Gamma host the snapshot and price data sources ask
/// (<see cref="ForecastFlowSamples.GammaAnswer"/>). <see cref="Requests"/> holds each reference or slug asked for.</summary>
public sealed class FakePredictionMarkets : IPredictionMarketSource, IHttpToolTransport
{
    public Func<string, PredictionMarket> Read { get; set; } = _ => S.Market();

    public ConcurrentQueue<string> Requests { get; } = new();

    public Task<PredictionMarket> GetMarketAsync(string market, CancellationToken cancellationToken)
    {
        Requests.Enqueue(market);
        return Task.FromResult(Read(market));
    }

    public Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (status, body) = S.GammaAnswer(request.RequestUri!.AbsolutePath, Read, out var slug);
        Requests.Enqueue(slug ?? request.RequestUri.AbsolutePath);
        return Task.FromResult(new HttpToolResponse(status, "application/json", System.Text.Encoding.UTF8.GetBytes(body), TooLarge: false));
    }
}

/// <summary>
/// FR-407–FR-416 (M80): the forecasting desk's <c>forecast</c> and <c>forecast-calibration</c> end to end on the Fake
/// provider and a fake market source, one test per §3.7 acceptance bullet (the adapter's is in the unit tests). The
/// agents' replies are scripted from <see cref="ForecastFlowSamples"/>, which the pack's unit tests check against the
/// schemas and rules.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class ForecastPackTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private WebApplicationFactory<Program> App(Script script, FakePredictionMarkets markets, TimeProvider? clock = null) =>
        AgentJobs.WithResponders(factory, script.All).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<IPredictionMarketSource>(markets);
            s.AddSingleton<IHttpToolTransport>(markets);
            if (clock is not null)
            {
                s.AddSingleton(clock);
            }
        }));

    private static async Task<Guid> StartAsync(ProjectFixture fixture, string? request = null)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = ForecastingPack.ForecastPipelineId, approvalMode = "autonomous", inputs = new { forecast_request = Json(request ?? S.Request()) } },
                Ct),
            HttpStatusCode.Created);
        return run.Id;
    }

    /// <summary>Starts a forecast run and drives it as far as it goes.</summary>
    private static async Task<Guid> RunAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, string? request = null)
    {
        var runId = await StartAsync(fixture, request);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return runId;
    }

    private static Task<PipelineRun> RowAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    private static Task<List<Artifact>> ArtifactsAsync(WebApplicationFactory<Program> app, Guid runId, string key) =>
        ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking()
            .Where(a => a.PipelineRunId == runId && a.Type == key).OrderBy(a => a.Version).ToListAsync(Ct));

    private static Task<StageExecution> ExecutionAsync(WebApplicationFactory<Program> app, Guid runId, string stage) =>
        ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == stage && e.Branch == null).OrderByDescending(e => e.EnteredAt).FirstAsync(Ct));

    /// <summary>The scripted Fake agents. Defaults: §4.94 example A, with a grounded news brief.</summary>
    private sealed class Script
    {
        public Script(params decimal[] forecasts)
        {
            var p = forecasts.Length == 3 ? forecasts : S.ExampleA;
            BaseRate = Sequence(ForecastingAgents.BaseRate, S.Forecast(p[0]));
            News = Sequence(ForecastingAgents.News, S.Forecast(p[1]));
            Skeptic = Sequence(ForecastingAgents.Skeptic, S.Forecast(p[2]));
        }

        public ScriptedAgent Analyst { get; init; } = Sequence(ForecastingAgents.NewsAnalyst, S.NewsBrief);

        public ScriptedAgent BaseRate { get; }

        public ScriptedAgent News { get; }

        public ScriptedAgent Skeptic { get; }

        public ScriptedAgent Writer { get; init; } = Sequence(ForecastingAgents.DeskWriter, S.DeskBrief);

        public ScriptedAgent Calibration { get; init; } = Sequence(ForecastingAgents.CalibrationWriter, S.CalibrationReport);

        public ScriptedAgent[] Forecasters => [BaseRate, News, Skeptic];

        public IFakeAgentResponder[] All => [Analyst, BaseRate, News, Skeptic, Writer, Calibration];

        public IEnumerable<string> Prompts => All.Cast<ScriptedAgent>().SelectMany(a => a.Prompts);

        /// <summary>An agent answering <paramref name="replies"/> in turn (the last one repeats).</summary>
        public static ScriptedAgent Sequence(string agent, params string[] replies) =>
            new(agent, (_, call) => replies[Math.Min(call, replies.Length) - 1]);
    }

    /// <summary>A Fake agent: <paramref name="reply"/> gets the prompt and the call number (from 1).</summary>
    private sealed class ScriptedAgent(string agent, Func<string, int, string> reply) : IFakeAgentResponder
    {
        private readonly ConcurrentQueue<string> _prompts = new();
        private int _calls;

        public string Agent => agent;

        public IReadOnlyList<string> Prompts => [.. _prompts];

        public string Respond(LlmRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            var prompt = request.System + "\n" + string.Join("\n", request.Messages.Select(m => m.Content));
            _prompts.Enqueue(prompt);
            return reply(prompt, Interlocked.Increment(ref _calls));
        }
    }
}
