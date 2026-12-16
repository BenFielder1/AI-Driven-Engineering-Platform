using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Studio;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121): a studio run pinned to the stored 0.9.0 <c>content-studio</c> definition (version 1,
/// naming <c>studio.brief-limits</c>, which isn't registered any more) proceeds through the alias: the rule checks its
/// brief exactly as the 0.9.0 guard did, beside the guards that stay compiled (research grounding, script traceability,
/// package rules).
/// </summary>
public sealed partial class StudioPackTests
{
    private const string ContentStudio090Hash = "924480f455eb8994c43e403f7a8a81400a934bc2583358d4af078167b76da188";

    [Fact]
    public async Task FR519_a_run_pinned_to_the_0_9_0_definition_runs_up_to_the_variant_pick()
    {
        var script = new Script
        {
            Researcher = Script.Sequence(StudioAgents.Researcher, S.NotesAttemptOne, S.Notes),
            Writer = Script.Sequence(StudioAgents.ScriptWriter, S.ScriptAttemptOne, S.ScriptFinal),
        };
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var runId = await StartPinnedTo090Async(app, fixture);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        // The compiled studio.research-grounding still rejected attempt 1 with R3 then R2, and passed attempt 2.
        var research = await RunsOfAsync(app, runId, StudioAgents.Researcher);
        Assert.Equal(2, research.Count);
        Assert.Contains("R3: f1 states \"2.1\", which isn't in its quote", research[0].Error, StringComparison.Ordinal);
        Assert.Contains("R2: f2's quote isn't in source s1", research[0].Error, StringComparison.Ordinal);
        Assert.Null(research[1].Error);

        // The compiled studio.script-traceability still rejected attempt 1 with S3 and S1, before the fact-checker.
        var writes = await RunsOfAsync(app, runId, StudioAgents.ScriptWriter);
        Assert.Equal(2, writes.Count);
        Assert.Contains("S3: sections[0].lines[1] states \"2.1\", which isn't in its facts (f1)", writes[0].Error, StringComparison.Ordinal);
        Assert.Contains("S1: sections[0].lines[2] is a claim with no fact ids", writes[0].Error, StringComparison.Ordinal);
        Assert.Null(writes[0].ValidatorFindings);
        Assert.Null(writes[1].Error);

        // The compiled studio.package-rules still sent v2 back with P1; then the pick waits.
        var v2 = script.Packager.Prompts.Where(p => VariantOf(p) == "v2").ToList();
        Assert.Equal(2, v2.Count);
        Assert.Contains("P1: title is 9 characters; write 20–70", v2[1], StringComparison.Ordinal);
        Assert.Equal(EngineGates.VariantSelect, (await PendingGateAsync(app, runId)).Type);
        var row = await RowAsync(app, runId);
        Assert.Equal((ContentStudio090Hash, GenericRunStatus.Active), (row.DefinitionHash, row.Status));
    }

    [Fact]
    public async Task FR519_a_run_pinned_to_the_0_9_0_definition_fails_scout_on_the_brief_limit_through_the_alias()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);
        var sources = string.Join(",", Enumerable.Range(1, 5).Select(i => $$"""{ "id": "s{{i}}", "title": "t", "text": "{{new string('x', 40_001)}}" }"""));

        var runId = await StartPinnedTo090Async(app, fixture, $$"""{ "sources": [ {{sources}} ] }""");
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var failed = Assert.Single(await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Type == EngineJobTypes.StageRun && j.Status == JobStatus.Failed)
            .ToListAsync(Ct)));
        Assert.StartsWith(EngineErrorCodes.PhasePreconditionFailed + ":", failed.LastError, StringComparison.Ordinal);
        Assert.Contains("content_brief: the sources hold 200,005 characters in all; paste at most 200,000", failed.LastError, StringComparison.Ordinal);
        var row = await RowAsync(app, runId);
        Assert.Equal((ContentStudio090Hash, "scout"), (row.DefinitionHash, row.CurrentStage));
        Assert.Empty(script.Prompts);
    }

    /// <summary>Starts a run and pins it to the stored 0.9.0 definition before it is driven.</summary>
    private static async Task<Guid> StartPinnedTo090Async(WebApplicationFactory<Program> app, ProjectFixture fixture, string? brief = null)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await PostStartAsync(fixture, brief ?? S.Brief()), HttpStatusCode.Created);
        var parsed = PipelineDefinitionLoader.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", "content-studio.0.9.0.pipeline.yaml"), Ct));
        var definition = parsed.Definition!;
        Assert.Equal(ContentStudio090Hash, DefinitionHash.Compute(definition));
        var json = DefinitionHash.CanonicalJson(definition);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pipeline_definitions (hash, pipeline_id, version, pack_id, canonical_json, created_at) VALUES ({ContentStudio090Hash}, {definition.Pipeline}, {definition.Version}, {StudioPack.PackId}, CAST({json} AS jsonb), now()) ON CONFLICT DO NOTHING",
                Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE pipeline_runs SET definition_hash = {ContentStudio090Hash} WHERE id = {run.Id}", Ct);
        });
        return run.Id;
    }
}
