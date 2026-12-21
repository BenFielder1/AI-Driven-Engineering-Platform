using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Packs;
using Tevrin.Engine.Api;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Careers;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-624 (1.1.0 M131): schedules and webhooks on a project copy of an official pack are checked against, and start, the
/// copy's pipelines, which keep the official ids.
/// </summary>
public sealed partial class TriggerTests
{
    /// <summary>Edits the careers project's <c>cv-tailor</c> prompt, which makes the project copy.</summary>
    private static async Task CopyCareersAsync(ProjectFixture fixture)
    {
        var path = $"/api/engine-projects/{fixture.Project.Id}/pack/agents/cv-tailor";
        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync(path, Ct));
        var pack = await ProjectApi.ReadAsync<PackAgentDto>(
            await fixture.Contributor.Client.PutAsJsonAsync(path, new { title = agent.Title, prompt = agent.Prompt + "\nBe brief.", version = agent.Version }, Ct));
        Assert.EndsWith("Be brief.", pack.Prompt, StringComparison.Ordinal);
    }

    /// <summary>The project's careers runs (<see cref="RunsAsync"/> counts the trigger fixtures' pipelines only).</summary>
    private static Task<List<PipelineRun>> CopyRunsAsync(WebApplicationFactory<Program> app, Guid projectId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking()
            .Where(r => r.ProjectId == projectId && (r.PipelineId == CareersPack.ApplicationPipelineId || r.PipelineId == CareersPack.DigestPipelineId))
            .ToListAsync(Ct));

    [Fact]
    public async Task FR624_a_schedule_on_a_copy_starts_the_copys_run()
    {
        var clock = new TriggerClock(MondayBeforeSix);
        await using var app = Create(factory, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await CopyCareersAsync(fixture);

        await ProjectApi.ReadAsync<PipelineScheduleDto>(
            await fixture.Owner.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-schedules", new { pipelineId = CareersPack.DigestPipelineId, cron = "0 6 * * 1", timezone = "Europe/London" }, Ct),
            HttpStatusCode.Created);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await QueueDueAsync(app, fixture.Project.Id));
        await RunFiresAsync(app, fixture.Project.Id);

        var run = Assert.Single(await CopyRunsAsync(app, fixture.Project.Id));
        Assert.Equal(CareersPack.DigestPipelineId, run.PipelineId);
        Assert.NotNull(run.PackVersionId); // the copy's version, not the official pack
    }

    [Fact]
    public async Task FR624_a_webhook_on_a_copy_starts_the_copys_run()
    {
        var clock = new TriggerClock(MondayBeforeSix);
        await using var app = Create(factory, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await CopyCareersAsync(fixture);
        foreach (var (key, content) in new[]
        {
            (CareersArtifacts.MasterCv, CareersFlowSamples.MasterCv), (CareersArtifacts.CandidateContact, CareersFlowSamples.Contact),
            (CareersArtifacts.SearchProfile, CareersFlowSamples.SearchProfile),
        })
        {
            var artifacts = $"{fixture.Path}/pipelines/{CareersPack.ApplicationPipelineId}/artifacts/{key}";
            var added = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
                await fixture.Contributor.Client.PostAsJsonAsync($"{artifacts}/versions", new { content = JsonSerializer.Deserialize<JsonElement>(content) }, Ct),
                HttpStatusCode.Created);
            await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(await fixture.Owner.Client.PostAsync($"{artifacts}/versions/{added.Version}/lock", null, Ct));
        }

        var webhook = await ProjectApi.ReadAsync<CreatedPipelineWebhookDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"{fixture.Path}/pipeline-webhooks", new { pipelineId = CareersPack.ApplicationPipelineId }, Ct),
            HttpStatusCode.Created);
        using var anonymous = app.CreateDefaultClient(TevrinApiFactory.BaseUri);
        var accepted = await ProjectApi.ReadAsync<PipelineWebhookAcceptedDto>(
            await SignedAsync(anonymous, clock, webhook.Id, webhook.Secret, CareersFlowSamples.Posting()), HttpStatusCode.Accepted);

        var run = Assert.Single(await CopyRunsAsync(app, fixture.Project.Id));
        Assert.Equal((accepted.RunId, CareersPack.ApplicationPipelineId), (run.Id, run.PipelineId));
        Assert.NotNull(run.PackVersionId);
    }
}
