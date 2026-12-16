using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Careers;
using static Tevrin.IntegrationTests.Pipelines.CareersFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121): a careers run pinned to the stored 0.9.0 <c>job-application</c> definition (version 1,
/// naming <c>careers.master-cv-valid</c>, <c>careers.fit-evidence</c>, <c>careers.fit-score</c>,
/// <c>careers.fit-threshold</c> and <c>careers.track</c>, none of which is registered any more) proceeds through the
/// aliases: the rules check, score, veto and track it exactly as the 0.9.0 guards and handlers did.
/// </summary>
public sealed partial class CareersPackTests
{
    private const string JobApplication090Hash = "24c9d20b6341ff05f226ae932eb79532cd4369ec38c54b8f57ef167c4f59b585";

    [Fact]
    public async Task FR519_a_run_pinned_to_the_0_9_0_definition_scores_vetoes_and_tracks_through_the_aliases()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await SeedSourcesAsync(fixture);

        var a = await StartPinnedTo090Async(app, fixture, Posting(HooliUrl));
        var b = await StartPinnedTo090Async(app, fixture, Posting(InitechUrl));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        // A: fit-score (via careers.fit-score) stored 50, and fit-threshold (via careers.fit-threshold) vetoed it under the old name.
        var rowA = await RowAsync(app, a);
        Assert.Equal((JobApplication090Hash, GenericRunStatus.Completed, "vetoed", "score"), (rowA.DefinitionHash, rowA.Status, rowA.Outcome, rowA.CurrentStage));
        Assert.Equal(
            [$"{CareersGuardNames.FitThreshold}: F1: fit 50 is below your threshold 60"],
            JsonSerializer.Deserialize<string[]>((await ExecutionAsync(app, a, "score")).VetoFindings!)!);

        // B: 94 strong, on to the review; approved and marked sent, track (via careers.track) records it.
        using (var fit = JsonDocument.Parse(Assert.Single(await ArtifactsAsync(app, b, CareersArtifacts.Fit)).Content))
        {
            Assert.Equal((94, "strong"), (fit.RootElement.GetProperty("score").GetInt32(), fit.RootElement.GetProperty("band").GetString()));
        }

        Assert.Equal("review", (await RowAsync(app, b)).CurrentStage);
        await DecideAsync(app, fixture, b, "approve", "Sending it myself");
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"/api/pipeline-runs/{b}/inputs/{CareersArtifacts.Submission}",
                Json("""{ "status": "sent", "sentAt": "2030-12-01T09:00:00Z", "channel": "portal" }"""),
                Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        using (var record = JsonDocument.Parse(Assert.Single(await ArtifactsAsync(app, b, CareersArtifacts.ApplicationRecord)).Content))
        {
            Assert.Equal(("applied", 94, b.ToString()), (record.RootElement.GetProperty("status").GetString(),
                record.RootElement.GetProperty("fitScore").GetInt32(), record.RootElement.GetProperty("runId").GetString()));
        }

        var done = await RowAsync(app, b);
        Assert.Equal((JobApplication090Hash, GenericRunStatus.Completed, "tracked"), (done.DefinitionHash, done.Status, done.PackStatus));
    }

    /// <summary>Starts a run with <paramref name="posting"/> and pins it to the stored 0.9.0 definition before it is driven.</summary>
    private static async Task<Guid> StartPinnedTo090Async(WebApplicationFactory<Program> app, ProjectFixture fixture, string posting)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await PostStartAsync(fixture, posting), HttpStatusCode.Created);
        var parsed = PipelineDefinitionLoader.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", "job-application.0.9.0.pipeline.yaml"), Ct));
        var definition = parsed.Definition!;
        Assert.Equal(JobApplication090Hash, DefinitionHash.Compute(definition));
        var json = DefinitionHash.CanonicalJson(definition);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pipeline_definitions (hash, pipeline_id, version, pack_id, canonical_json, created_at) VALUES ({JobApplication090Hash}, {definition.Pipeline}, {definition.Version}, {CareersPack.PackId}, CAST({json} AS jsonb), now()) ON CONFLICT DO NOTHING",
                Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE pipeline_runs SET definition_hash = {JobApplication090Hash} WHERE id = {run.Id}", Ct);
        });
        return run.Id;
    }
}
