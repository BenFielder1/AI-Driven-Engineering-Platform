using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-373, FR-374, §4.83 (M75): recording declared outcomes on <c>fixture-outcomes</c> runs through
/// <c>POST /api/pipeline-runs/{runId}/outcomes</c> with <c>{ metric, value, observedAt?, note? }</c>: the engine resolves the
/// assessor's run and its <c>interviewProbability</c>, a second record supersedes the first, an undeclared metric or a
/// non-binary Brier value is 400 <c>VALIDATION</c>, a run vetoed at the scout is 409 <c>OUTCOME_TARGET_MISSING</c>, and
/// the prompt comparison counts only the current score.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class DeclaredOutcomeTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Job = """{ "company": "Acme", "title": "Engineer" }""";
    private const string Assessment = """{ "interviewProbability": 0.7, "offerProbability": 0.2 }""";

    private static WebApplicationFactory<Program> Create(TevrinApiFactory api) =>
        FixtureFlowApp.Create(api, new PositionLimit(), new ScriptedResponder("scout", Job), new ScriptedResponder("assessor", Assessment));

    private static async Task<PipelineRunDto> RunAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, string posting = "Engineer at Acme.")
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = FlowFixturePack.Outcomes, approvalMode = "advisory", inputs = new { posting } },
                Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return run;
    }

    [Fact]
    public async Task FR374_section_4_83_example_interview_1_scores_0_09_then_0_scores_0_49_and_supersedes_the_first()
    {
        await using var app = Create(factory);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var run = await RunAsync(app, fixture);
        var outcomes = $"/api/pipeline-runs/{run.Id}/outcomes";
        var assessor = await ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking()
            .SingleAsync(r => r.PipelineRunId == run.Id && r.Stage == "assess" && r.Agent == "assessor", Ct));

        var first = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "interview", value = 1, note = "Phone screen." }, Ct),
            HttpStatusCode.Created);
        Assert.Equal(("interview", OutcomeScoreKind.ProbabilityBrier, (double?)0.7, 1d), (first.Metric, first.Kind, first.Prediction, first.Value));
        Assert.Equal(0.09, first.Score, 10);
        Assert.Equal((assessor.Id, true, (DateTimeOffset?)null), (first.Target.AgentRunId!.Value, first.Declared, first.SupersededAt));
        Assert.Equal($"user:{fixture.Contributor.User!.Id}", first.Source);
        Assert.Equal("Phone screen.", first.Note);

        var second = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "interview", value = 0 }, Ct),
            HttpStatusCode.Created);
        Assert.Equal(0.49, second.Score, 10);

        var listed = await ProjectApi.ReadAsync<List<OutcomeScoreDto>>(await fixture.Viewer.Client.GetAsync(outcomes, Ct));
        Assert.Equal([first.Id, second.Id], listed.Select(s => s.Id));
        Assert.NotNull(listed[0].SupersededAt);
        Assert.Null(listed[1].SupersededAt);
        Assert.All(listed, s => Assert.True(s.Declared));
        Assert.Equal(["Phone screen.", null], listed.Select(s => s.Note));
        Assert.Equal("Phone screen.", await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().Where(s => s.Id == first.Id).Select(s => s.Note).SingleAsync(Ct)));

        // A number outcome stores its value; the prompt comparison counts only the current interview score.
        var salary = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "salary", value = 52000, observedAt = "2030-12-01T09:00:00Z" }, Ct),
            HttpStatusCode.Created);
        Assert.Equal((52000d, (double?)null), (salary.Score, salary.Prediction));
        var stats = await ProjectApi.ReadAsync<List<PromptStatsDto>>(
            await fixture.Viewer.Client.GetAsync($"/api/pipelines/{FlowFixturePack.Outcomes}/prompt-stats?projectId={fixture.Project.Id}", Ct));
        var interview = stats.Single(s => s.AgentKey == "assessor").Outcomes.Single(o => o.Metric == "interview");
        Assert.Equal((1, 0.49), (interview.Count, Math.Round(interview.MeanScore, 10)));
    }

    [Fact]
    public async Task FR374_an_undeclared_metric_or_a_brier_value_outside_0_and_1_is_VALIDATION_and_a_viewer_is_FORBIDDEN()
    {
        await using var app = Create(factory);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var run = await RunAsync(app, fixture);
        var outcomes = $"/api/pipeline-runs/{run.Id}/outcomes";

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "offer", value = 1 }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "interview", value = 0.5 }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(outcomes, new { metric = "interview", value = 1, note = new string('n', 2001) }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await fixture.Viewer.Client.PostAsJsonAsync(outcomes, new { metric = "interview", value = 1 }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(
            await fixture.Outsider.Client.PostAsJsonAsync(outcomes, new { metric = "interview", value = 1 }, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Equal(0, await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().CountAsync(s => s.PipelineRunId == run.Id, Ct)));
    }

    [Fact]
    public async Task FR374_a_run_vetoed_at_the_scout_is_OUTCOME_TARGET_MISSING()
    {
        await using var app = Create(factory);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var run = await RunAsync(app, fixture, "DUPLICATE: Engineer at Acme.");
        var vetoed = await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct));
        Assert.Equal((GenericRunStatus.Completed, "scout", "vetoed"), (vetoed.Status, vetoed.CurrentStage, vetoed.Outcome));

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{run.Id}/outcomes", new { metric = "interview", value = 1 }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.OutcomeTargetMissing);
        Assert.Equal(0, await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().CountAsync(s => s.PipelineRunId == run.Id, Ct)));
    }

    [Fact]
    public async Task FR374_the_free_form_body_is_unchanged_on_a_pipeline_with_declared_outcomes()
    {
        await using var app = Create(factory);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var run = await RunAsync(app, fixture);
        var scout = await ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking().SingleAsync(r => r.PipelineRunId == run.Id && r.Agent == "scout", Ct));

        var body = new
        {
            target = new { agentRunId = scout.Id },
            metric = "interview",
            kind = "probability_brier",
            value = 1,
            prediction = 0.2,
            observedAt = "2030-12-01T09:00:00Z",
            source = "crm",
        };
        var created = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{run.Id}/outcomes", body, Ct), HttpStatusCode.Created);

        Assert.Equal((false, "crm", scout.Id), (created.Declared, created.Source, created.Target.AgentRunId!.Value));
        Assert.Equal(0.64, created.Score, 10);

        // A note belongs to the declared form only; the free-form body doesn't drop it silently.
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{run.Id}/outcomes", new
            {
                target = new { agentRunId = scout.Id },
                metric = "won",
                kind = "number",
                value = 1,
                observedAt = "2030-12-01T09:00:00Z",
                source = "crm",
                note = "Signed.",
            }, Ct),
            HttpStatusCode.BadRequest,
            ErrorCodes.Validation);
        Assert.Equal(1, await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().CountAsync(s => s.PipelineRunId == run.Id, Ct)));
    }

    [Fact]
    public async Task FR374_an_invalidated_target_output_is_OUTCOME_TARGET_MISSING_until_the_stage_reruns()
    {
        await using var app = Create(factory);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var run = await RunAsync(app, fixture);
        foreach (var status in new[] { ArtifactStatus.Invalidated, ArtifactStatus.Rejected, ArtifactStatus.Corrupted })
        {
            // As a rollback leaves it before the stage reruns: the assessment is no longer a current output.
            await ProjectApi.WithDbAsync(app, async db =>
            {
                await db.Artifacts.Where(a => a.PipelineRunId == run.Id && a.Type == "assessment").ExecuteUpdateAsync(a => a.SetProperty(x => x.Status, status), Ct);
                return true;
            });

            await Problems.AssertAsync(
                await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{run.Id}/outcomes", new { metric = "interview", value = 1 }, Ct),
                HttpStatusCode.Conflict,
                ErrorCodes.OutcomeTargetMissing);
        }

        Assert.Equal(0, await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().CountAsync(s => s.PipelineRunId == run.Id, Ct)));
    }

    [Fact]
    public async Task FR374_a_run_pinned_to_an_unknown_definition_is_DEFINITION_UNAVAILABLE()
    {
        await using var app = Create(factory);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var run = await RunAsync(app, fixture);
        var hash = new string('e', 64);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pipeline_definitions (hash, pipeline_id, version, pack_id, canonical_json, created_at) VALUES ({hash}, 'fixture-outcomes', 0, 'flow', CAST('{{}}' AS jsonb), now()) ON CONFLICT DO NOTHING",
                Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE pipeline_runs SET definition_hash = {hash} WHERE id = {run.Id}", Ct);
            return true;
        });

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{run.Id}/outcomes", new { metric = "interview", value = 1 }, Ct),
            HttpStatusCode.Conflict,
            ErrorCodes.DefinitionUnavailable);
    }
}
