using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Studio;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-401, FR-405, FR-400: determinism, the repeat veto over a year of runs, publish approval and the declared
/// outcomes.</summary>
public sealed partial class StudioPackTests
{
    [Fact]
    public async Task FR405_the_same_inputs_twice_give_production_packs_with_the_same_hash_and_nothing_is_external()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var first = await RunAsync(app, fixture);
        await PickAsync(app, fixture, first, "v3");
        var second = await RunAsync(app, fixture);
        await PickAsync(app, fixture, second, "v3");

        var a = Assert.Single(await ArtifactsAsync(app, first, StudioArtifacts.ProductionPack));
        var b = Assert.Single(await ArtifactsAsync(app, second, StudioArtifacts.ProductionPack));
        Assert.Equal(a.ContentHash, b.ContentHash);
        Assert.Equal(a.Content, b.Content);
        Assert.Empty(await ProjectApi.WithDbAsync(app, db => db.ApprovalGates.AsNoTracking()
            .Where(g => g.ProjectId == fixture.Project.Id && g.Type == EngineGates.ExternalAction).ToListAsync(Ct)));
    }

    [Fact]
    public async Task FR401_a_topic_matching_a_run_from_200_days_ago_is_vetoed_with_V1()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var runId = await StartAsync(fixture);
        var prior = await SeedPriorRunAsync(app, fixture.Project.Id, runId, daysAgo: 200);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var row = await RowAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, "vetoed"), (row.Status, row.Outcome));
        var started = prior.StartedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(
            [$"{StudioGuardNames.RepeatTopic}: V1: same topic as run {prior.Id} started {started}"],
            JsonSerializer.Deserialize<string[]>((await ExecutionAsync(app, runId, "scout")).VetoFindings!)!);
        Assert.Single(script.Scout.Prompts);
        // The scout's from_runs list holds the seeded earlier topic (its own output isn't in its prompt).
        Assert.Contains(SeededTitle, script.Scout.Prompts[0], StringComparison.Ordinal);
        Assert.Empty(script.Researcher.Prompts);
    }

    [Fact]
    public async Task FR401_a_topic_matching_a_run_from_400_days_ago_continues_and_allowRepeat_continues_within_the_year()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var old = await StartAsync(fixture);
        await SeedPriorRunAsync(app, fixture.Project.Id, old, daysAgo: 400);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        Assert.Null((await RowAsync(app, old)).Outcome);
        Assert.Single(await RunsOfAsync(app, old, StudioAgents.Researcher));

        var allowed = await StartAsync(fixture, S.Brief(allowRepeat: true));
        await SeedPriorRunAsync(app, fixture.Project.Id, allowed, daysAgo: 200);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        Assert.Null((await RowAsync(app, allowed)).Outcome);
        Assert.Single(await RunsOfAsync(app, allowed, StudioAgents.Researcher));
    }

    [Fact]
    public async Task FR400_FR405_publish_approval_completes_the_run_and_views_7d_is_recorded_on_the_chosen_package()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);
        var runId = await RunAsync(app, fixture);
        await PickAsync(app, fixture, runId, "v3");

        var gate = await PendingGateAsync(app, runId);
        await AssertPublishCopyAsync(fixture, runId, gate.Id);
        await ProjectApi.ReadAsync<PipelineGateDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/gates/{gate.Id}/approve", new { comment = "Publishing it myself" }, Ct));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var done = await RowAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, (string?)null), (done.Status, done.Outcome));
        Assert.Equal(ArtifactStatus.Locked, Assert.Single(await ArtifactsAsync(app, runId, StudioArtifacts.ProductionPack)).Status);

        await ProjectApi.ReadAsync<JsonElement>(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/outcomes", new { metric = "views_7d", value = 1250 }, Ct),
            HttpStatusCode.Created);
        var score = Assert.Single(await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking()
            .Where(o => o.PipelineRunId == runId && o.Metric == "views_7d").ToListAsync(Ct)));
        var promoted = Assert.Single(await ArtifactsAsync(app, runId, StudioArtifacts.Package), p => p.Variant is null);
        using (var package = JsonDocument.Parse(promoted.Content))
        {
            // The stored JSON may escape characters (the title's apostrophe), so compare the parsed value.
            Assert.Equal(S.TitleV3, package.RootElement.GetProperty("title").GetString());
        }

        Assert.Equal(promoted.AgentRunId, score.AgentRunId);
    }

    /// <summary>FR-405, §7 (M79b): the pending <c>publish_approval</c> gate carries the definition's copy, on the run's
    /// gate list and in the gate inbox, so the UI shows "Tevrin publishes nothing" without frontend copy.</summary>
    private static async Task AssertPublishCopyAsync(ProjectFixture fixture, Guid runId, Guid gateId)
    {
        var listed = Assert.Single(
            await ProjectApi.ReadAsync<List<PipelineGateDto>>(await fixture.Viewer.Client.GetAsync($"/api/pipeline-runs/{runId}/gates", Ct)),
            g => g.Id == gateId);
        var item = Assert.Single(
            (await ProjectApi.ReadAsync<PipelineGateInboxPageDto>(
                await fixture.Owner.Client.GetAsync(new Uri($"/api/pipeline-gates?gateType={StudioGates.PublishApproval}&limit=200", UriKind.Relative), Ct))).Items,
            i => i.Gate.Id == gateId);

        Assert.Equal(StudioGates.PublishApproval, item.Gate.Type);
        Assert.NotNull(item.Gate.Description);
        Assert.StartsWith("Tevrin publishes nothing.", item.Gate.Description, StringComparison.Ordinal);
        Assert.Contains("publish the video yourself", item.Gate.Description, StringComparison.Ordinal);
        Assert.Equal(item.Gate.Description, listed.Description);
    }

    /// <summary>The seeded earlier run's working title: the sample's, with another slug-neutral character.</summary>
    private const string SeededTitle = "What falling inflation means for your savings!";

    /// <summary>
    /// Seeds a completed <c>content-studio</c> run of the project, started <paramref name="daysAgo"/> days before
    /// <paramref name="currentRunId"/> (and completed an hour later), whose topic has the sample's working title.
    /// </summary>
    private static Task<PipelineRun> SeedPriorRunAsync(WebApplicationFactory<Program> app, Guid projectId, Guid currentRunId, int daysAgo) =>
        ProjectApi.WithDbAsync(app, async db =>
        {
            var current = await db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == currentRunId, Ct);
            var start = current.StartedAt.AddDays(-daysAgo);
            var run = new PipelineRun
            {
                ProjectId = projectId,
                PipelineId = StudioPack.PipelineId,
                DefinitionHash = current.DefinitionHash,
                CurrentStage = "review",
                PackStatus = "produced",
                Status = GenericRunStatus.Completed,
                ApprovalMode = ApprovalMode.Advisory,
                StartedAt = start,
                CompletedAt = start.AddHours(1),
            };
            db.PipelineRuns.Add(run);
            var topic = S.Topic(SeededTitle);
            db.Artifacts.Add(new Artifact
            {
                ProjectId = projectId,
                PipelineRunId = run.Id,
                Type = StudioArtifacts.Topic,
                Version = 1,
                Content = topic,
                ContentHash = ContentHash.Compute(topic),
                Status = ArtifactStatus.Locked,
                CheckpointAtCreation = 1,
                CreatedAt = start,
            });
            await db.SaveChangesAsync(Ct);
            return run;
        });
}
