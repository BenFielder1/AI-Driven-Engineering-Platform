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
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Markets;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-418: a fake price source (no test calls Alpaca): it answers <see cref="Bars"/> and <see cref="Asset"/> and
/// records requests.</summary>
public sealed class FakePriceHistory : IPriceHistorySource
{
    public Func<DateTimeOffset, DateTimeOffset, IReadOnlyList<DailyBar>> Bars { get; set; } = S.Between;

    public Func<string, MarketAsset> Asset { get; set; } = symbol => S.Asset(symbol);

    public ConcurrentQueue<string> Requests { get; } = new();

    public Task<IReadOnlyList<DailyBar>> GetDailyBarsAsync(string symbol, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken)
    {
        Requests.Enqueue("bars " + symbol);
        return Task.FromResult(Bars(since, until));
    }

    public Task<MarketAsset> GetAssetAsync(string symbol, CancellationToken cancellationToken)
    {
        Requests.Enqueue("asset " + symbol);
        return Task.FromResult(Asset(symbol));
    }
}

/// <summary>
/// FR-418–FR-429 (M81): the market research desk's <c>market-research</c> end to end on the Fake provider and a fake price
/// source, one test per §3.8 acceptance bullet (the adapter's own are in the unit tests). The agents' replies are scripted
/// from <see cref="MarketsFlowSamples"/>, which the pack's unit tests check against the schemas and rules. Run creation
/// answers 201.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class MarketsPackTests(TevrinApiFactory factory)
{
    private const string Pipeline = MarketsPack.PipelineId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    /// <summary>The app with the scripted agents, <paramref name="prices"/> as the price source (none: the real Alpaca
    /// adapter, unconfigured) and a clock at <paramref name="clock"/> (default <see cref="S.Start"/>).</summary>
    private WebApplicationFactory<Program> App(Script script, FakePriceHistory? prices, TriggerClock? clock = null) =>
        AgentJobs.WithResponders(factory, script.All).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            if (prices is not null)
            {
                s.AddSingleton<IPriceHistorySource>(prices);
            }

            s.AddSingleton<TimeProvider>(clock ?? new TriggerClock(S.Start));
        }));

    private static string ArtifactPath(ProjectFixture fixture, string key) => $"{fixture.Path}/pipelines/{Pipeline}/artifacts/{key}";

    /// <summary>Adds and locks the desk profile and the portfolio (project scope, approval required).</summary>
    private static async Task SeedDeskAsync(ProjectFixture fixture)
    {
        foreach (var (key, content) in new[] { (MarketsArtifacts.DeskProfile, S.DeskProfile), (MarketsArtifacts.Portfolio, S.Portfolio) })
        {
            var added = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
                await fixture.Contributor.Client.PostAsJsonAsync($"{ArtifactPath(fixture, key)}/versions", new { content = Json(content) }, Ct),
                HttpStatusCode.Created);
            await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
                await fixture.Owner.Client.PostAsync($"{ArtifactPath(fixture, key)}/versions/{added.Version}/lock", null, Ct));
        }
    }

    private static async Task<ProjectFixture> DeskAsync(WebApplicationFactory<Program> app)
    {
        var fixture = await ProjectApi.EngineFixtureAsync(app, MarketsPack.PackId);
        await SeedDeskAsync(fixture);
        return fixture;
    }

    private static async Task<Guid> StartAsync(ProjectFixture fixture, string mode = "advisory", string? request = null)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = Pipeline, approvalMode = mode, inputs = new { research_request = Json(request ?? S.Request()) } },
                Ct),
            HttpStatusCode.Created);
        Assert.Equal(2, run.PinnedArtifacts.Count);
        return run.Id;
    }

    /// <summary>Starts a run and drives it as far as it goes.</summary>
    private static async Task<Guid> RunAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, string mode = "advisory", string? request = null)
    {
        var runId = await StartAsync(fixture, mode, request);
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
            .Where(e => e.PipelineRunId == runId && e.StageId == stage).OrderByDescending(e => e.EnteredAt).FirstAsync(Ct));

    private static Task<List<ApprovalGate>> GatesAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.ApprovalGates.AsNoTracking().Where(g => g.PipelineRunId == runId).OrderBy(g => g.CreatedAt).ToListAsync(Ct));

    /// <summary>The scripted Fake agents. Defaults: a clean run whose risk manager approves.</summary>
    private sealed class Script
    {
        public ScriptedAgent Scanner { get; init; } = Sequence(MarketsAgents.Scanner, S.Scan);

        public ScriptedAgent Bull { get; init; } = Sequence(MarketsAgents.BullAnalyst, S.BullCase);

        public ScriptedAgent Bear { get; init; } = Sequence(MarketsAgents.BearAnalyst, S.BearCase);

        public ScriptedAgent BullRebuttal { get; init; } = Sequence(MarketsAgents.BullRebuttal, S.BullRebuttal);

        public ScriptedAgent BearRebuttal { get; init; } = Sequence(MarketsAgents.BearRebuttal, S.BearRebuttal);

        public ScriptedAgent Manager { get; init; } = Sequence(MarketsAgents.PortfolioManager, S.Proposal);

        public ScriptedAgent Risk { get; init; } = Sequence(MarketsAgents.RiskManager, S.RiskApprove);

        public ScriptedAgent PostMortem { get; init; } = Sequence(MarketsAgents.PostMortem, S.Postmortem);

        public IFakeAgentResponder[] All => [Scanner, Bull, Bear, BullRebuttal, BearRebuttal, Manager, Risk, PostMortem];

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
