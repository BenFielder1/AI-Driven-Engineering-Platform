using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-393, §4.87 (0.9.0, M78): a route or a veto's <c>on_veto: { to }</c> that moves a run back gives the re-entered
/// stage's agent the reason as feedback on its next attempt, on the Fake provider with <c>fixture-editorial</c> and
/// <c>fixture-veto</c>; the re-entered attempt's <c>agent_run</c> timeline and replay entries carry it as <c>feedback</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class BackwardMoveFeedbackTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Approve = """{ "approve": true }""";

    private static async Task<Guid> StartAsync(ProjectFixture fixture, string pipelineId, object inputs)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs", new { pipelineId, approvalMode = "advisory", inputs }, Ct),
            HttpStatusCode.Created);
        return run.Id;
    }

    private static Task<PipelineRun> RunAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    /// <summary>FR-393 (engine UI): the run's entries on the timeline or the replay.</summary>
    private static async Task<IReadOnlyList<PipelineTimelineItemDto>> ItemsAsync(ProjectFixture fixture, Guid runId, string view) =>
        (await ProjectApi.ReadAsync<PipelineTimelinePageDto>(
            await fixture.Viewer.Client.GetAsync($"/api/pipeline-runs/{runId}/{view}?limit=200", Ct))).Items;

    /// <summary>An agent's <c>agent_run</c> entries, oldest first.</summary>
    private static List<PipelineTimelineItemDto> AgentRunItems(IEnumerable<PipelineTimelineItemDto> items, string agentKey) =>
        [.. items.Where(i => i.Kind == PipelineTimelineKind.AgentRun && i.AgentKey == agentKey).OrderBy(i => i.At)];

    [Fact]
    public async Task FR393_the_editors_route_reason_is_the_researchers_feedback_and_the_revision_count_is_1()
    {
        const string Reason = "Source s2 is from 2019; find newer data";
        var researcher = new RecordingResponder("researcher", "# Notes\n\nTides follow the moon.");
        var editor = new ScriptedResponder("editor", $$"""{ "route": "research", "route_reason": "{{Reason}}" }""", """{ "route": "continue" }""");
        await using var app = FixtureFlowApp.Create(factory, new PositionLimit(), researcher, editor);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var runId = await StartAsync(fixture, FlowFixturePack.Editorial, new { topic = "Tides" });

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var run = await RunAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, 1), (run.Status, run.Revisions));
        Assert.Equal(2, researcher.Prompts.Count);
        Assert.DoesNotContain("Sent back by", researcher.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("Sent back by edit (route)\n" + Reason, researcher.Prompts[1], StringComparison.Ordinal);

        // The re-entered attempt's agent run records the feedback it was given.
        var runs = (await AgentJobs.RunsAsync(app, fixture.Project.Id)).Where(r => r.PipelineRunId == runId && r.Agent == "researcher").OrderBy(r => r.CreatedAt).ToList();
        Assert.Equal(2, runs.Count);
        Assert.Null(runs[0].UserFeedback);
        Assert.Contains(Reason, runs[1].UserFeedback, StringComparison.Ordinal);

        // FR-393 (engine UI): the timeline and the replay show it on the re-entered attempt only.
        foreach (var view in new[] { "timeline", "replay" })
        {
            var items = AgentRunItems(await ItemsAsync(fixture, runId, view), "researcher");
            Assert.Equal(2, items.Count);
            Assert.Null(items[0].Feedback);
            Assert.StartsWith("Sent back by edit (route)\n" + Reason, items[1].Feedback, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FR393_a_route_without_a_reason_says_so()
    {
        var writer = new RecordingResponder("writer", "# Draft\n\nThe tides.");
        var editor = new ScriptedResponder("editor", "# Edit\n\nroute: write\n", "# Edited\n\nroute: continue\n");
        await using var app = FixtureFlowApp.Create(factory, new PositionLimit(), writer, editor);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var runId = await StartAsync(fixture, FlowFixturePack.Editorial, new { topic = "Tides" });

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Equal(GenericRunStatus.Completed, (await RunAsync(app, runId)).Status);
        Assert.Equal(2, writer.Prompts.Count);
        Assert.Contains("Sent back by edit with no reason.", writer.Prompts[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR393_a_vetos_findings_are_the_proposers_next_prompt()
    {
        var trader = new RecordingResponder("trader", "# Proposal\n\nBuy ACME.");
        var risk = new ScriptedResponder("risk-manager", """{ "findings": ["K1: size 8% > 5%"] }""", Approve);
        await using var app = FixtureFlowApp.Create(factory, new PositionLimit(), trader, new ScriptedResponder("sizer", """{ "size": 8 }"""), risk);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var runId = await StartAsync(fixture, FlowFixturePack.Veto, new { signal = "Buy ACME." });

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var run = await RunAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, 1), (run.Status, run.Revisions));
        Assert.Equal(2, trader.Prompts.Count);
        Assert.DoesNotContain("Vetoed at", trader.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("Vetoed at size\nrisk-manager: K1: size 8% > 5%", trader.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("K1: size 8% > 5%", trader.Prompts[1], StringComparison.Ordinal);

        // FR-393 (engine UI): the re-entered attempt's timeline and replay entries show the veto.
        foreach (var view in new[] { "timeline", "replay" })
        {
            var all = await ItemsAsync(fixture, runId, view);
            var items = AgentRunItems(all, "trader");
            Assert.Equal(2, items.Count);
            Assert.Null(items[0].Feedback);
            Assert.StartsWith("Vetoed at size\nrisk-manager: K1: size 8% > 5%", items[1].Feedback, StringComparison.Ordinal);
            Assert.All(all.Where(i => i.Kind != PipelineTimelineKind.AgentRun), i => Assert.Null(i.Feedback));
        }
    }

    [Fact]
    public async Task FR393_the_feedback_is_for_the_reentered_entry_only()
    {
        // The editor routes back to write twice with different reasons: each writer attempt sees only its own.
        var writer = new RecordingResponder("writer", "# Draft\n\nThe tides.");
        var editor = new ScriptedResponder(
            "editor",
            """{ "route": "write", "route_reason": "Shorter, please." }""",
            """{ "route": "write", "route_reason": "Add a source." }""",
            """{ "route": "continue" }""");
        await using var app = FixtureFlowApp.Create(factory, new PositionLimit(), writer, editor);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var runId = await StartAsync(fixture, FlowFixturePack.Editorial, new { topic = "Tides" });

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Equal((GenericRunStatus.Completed, 2), ((await RunAsync(app, runId)).Status, (await RunAsync(app, runId)).Revisions));
        Assert.Equal(3, writer.Prompts.Count);
        Assert.Contains("Shorter, please.", writer.Prompts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("Add a source.", writer.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("Add a source.", writer.Prompts[2], StringComparison.Ordinal);
        Assert.DoesNotContain("Shorter, please.", writer.Prompts[2], StringComparison.Ordinal);
    }
}
