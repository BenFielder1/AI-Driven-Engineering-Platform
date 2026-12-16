using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Studio;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-398–FR-405 (M79): the content studio's <c>content-studio</c> end to end on the Fake provider, one test per §3.6
/// acceptance bullet. The channel profile is a locked project-scope artifact (FR-352); the agents' replies are scripted
/// (<see cref="Script"/>, from <see cref="StudioFlowSamples"/>, which the pack's unit tests check against the schemas and
/// rules).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class StudioPackTests(TevrinApiFactory factory)
{
    private const string Pipeline = StudioPack.PipelineId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private WebApplicationFactory<Program> App(Script script) => AgentJobs.WithResponders(factory, script.All);

    private static string ArtifactPath(ProjectFixture fixture, string key) => $"{fixture.Path}/pipelines/{Pipeline}/artifacts/{key}";

    /// <summary>Adds and locks the channel profile.</summary>
    private static async Task SeedProfileAsync(ProjectFixture fixture)
    {
        var added = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{ArtifactPath(fixture, StudioArtifacts.ChannelProfile)}/versions", new { content = Json(S.ChannelProfile) }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Owner.Client.PostAsync($"{ArtifactPath(fixture, StudioArtifacts.ChannelProfile)}/versions/{added.Version}/lock", null, Ct));
    }

    private static Task<HttpResponseMessage> PostStartAsync(ProjectFixture fixture, string brief) =>
        fixture.Contributor.Client.PostAsJsonAsync(
            $"{fixture.Path}/pipeline-runs", new { pipelineId = Pipeline, approvalMode = "advisory", inputs = new { content_brief = Json(brief) } }, Ct);

    private static async Task<Guid> StartAsync(ProjectFixture fixture, string? brief = null)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await PostStartAsync(fixture, brief ?? S.Brief()), HttpStatusCode.Created);
        Assert.Single(run.PinnedArtifacts);
        return run.Id;
    }

    /// <summary>Starts a run and drives it as far as it goes.</summary>
    private static async Task<Guid> RunAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, string? brief = null)
    {
        var runId = await StartAsync(fixture, brief);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return runId;
    }

    private static Task<PipelineRun> RowAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    private static async Task<List<AgentRun>> RunsOfAsync(WebApplicationFactory<Program> app, Guid runId, string agent) =>
        await ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking()
            .Where(r => r.PipelineRunId == runId && r.Agent == agent).OrderBy(r => r.CreatedAt).ToListAsync(Ct));

    private static Task<List<Artifact>> ArtifactsAsync(WebApplicationFactory<Program> app, Guid runId, string key) =>
        ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking()
            .Where(a => a.PipelineRunId == runId && a.Type == key).OrderBy(a => a.Version).ToListAsync(Ct));

    private static Task<List<ApprovalGate>> GatesAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.ApprovalGates.AsNoTracking().Where(g => g.PipelineRunId == runId).OrderBy(g => g.CreatedAt).ToListAsync(Ct));

    private static async Task<ApprovalGate> PendingGateAsync(WebApplicationFactory<Program> app, Guid runId) =>
        Assert.Single(await GatesAsync(app, runId), g => g.Status == GateStatus.Pending);

    private static Task<StageExecution> ExecutionAsync(WebApplicationFactory<Program> app, Guid runId, string stage) =>
        ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == stage).OrderByDescending(e => e.EnteredAt).FirstAsync(Ct));

    /// <summary>Picks <paramref name="choice"/> at the pending <c>variant_select</c> gate and drives on.</summary>
    private static async Task PickAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, Guid runId, string choice)
    {
        var gate = await PendingGateAsync(app, runId);
        Assert.Equal(EngineGates.VariantSelect, gate.Type);
        await ProjectApi.ReadAsync<PipelineGateDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/gates/{gate.Id}/approve", new { choice }, Ct));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
    }

    /// <summary>The scripted Fake agents. Defaults: a clean run through to the <c>variant_select</c> gate.</summary>
    private sealed class Script
    {
        public ScriptedAgent Scout { get; init; } = Sequence(StudioAgents.TopicScout, S.Topic());

        public ScriptedAgent Researcher { get; init; } = Sequence(StudioAgents.Researcher, S.Notes);

        public ScriptedAgent Writer { get; init; } = Sequence(StudioAgents.ScriptWriter, S.ScriptFinal);

        public ScriptedAgent Checker { get; init; } = Sequence(StudioAgents.ScriptFactChecker, S.PassWithWarning);

        public ScriptedAgent Editor { get; init; } = Sequence(StudioAgents.Editor, S.Edit());

        /// <summary>v1, v2 and v3 each answer their own title; v2's first answer is too short (P1), and its retry (whose
        /// feedback names P1) is fixed.</summary>
        public ScriptedAgent Packager { get; init; } = new(StudioAgents.Packager, (prompt, _) => VariantOf(prompt) switch
        {
            "v1" => S.Package(S.TitleV1),
            "v2" => S.Package(prompt.Contains("P1: title is 9 characters", StringComparison.Ordinal) ? S.TitleV2 : S.TitleTooShort),
            _ => S.Package(S.TitleV3),
        });

        public IFakeAgentResponder[] All => [Scout, Researcher, Writer, Checker, Editor, Packager];

        public IEnumerable<string> Prompts => new[] { Scout, Researcher, Writer, Checker, Editor, Packager }.SelectMany(a => a.Prompts);

        /// <summary>An agent answering <paramref name="replies"/> in turn (the last one repeats).</summary>
        public static ScriptedAgent Sequence(string agent, params string[] replies) =>
            new(agent, (_, call) => replies[Math.Min(call, replies.Length) - 1]);
    }

    [GeneratedRegex(@"variant (v\d+), so make it distinct")]
    private static partial Regex VariantLine();

    private static string VariantOf(string prompt) => VariantLine().Match(prompt).Groups[1].Value;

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
