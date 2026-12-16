using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Coach;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-440–FR-443 (1.0.0 M86): project kinds. Engine projects are created through <c>POST /api/engine-projects</c>, listed
/// only with <c>?kind=engine</c>, have no Git, Stack or Deployment settings, and run only their pack's pipelines.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class EngineProjectTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Official(string name, string packId = CoachPack.PackId, string? description = null) =>
        new { name, description, source = new { type = "official", packId } };

    [Fact]
    public async Task FR441_an_official_source_creates_an_engine_project_bound_to_the_pack_with_the_caller_as_Owner()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var name = ProjectApi.UniqueName("coach");

        var response = await owner.Client.PostAsJsonAsync("/api/engine-projects", Official(name, description: "  Marathon block  "), Ct);
        var created = await ProjectApi.ReadAsync<ProjectDto>(response, HttpStatusCode.Created);

        Assert.Equal($"/api/projects/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((ProjectKind.Engine, "Marathon block", CoachPack.PackId), (created.Kind, created.Description, created.Pack?.Slug));
        var read = await ProjectApi.ReadAsync<ProjectDto>(await owner.Client.GetAsync($"/api/projects/{created.Id}", Ct));
        Assert.Equal((ProjectKind.Engine, "Impulse coaching"), (read.Kind, read.Pack?.Title));
        var (runs, jobs) = await ProjectApi.WithDbAsync(factory, async db => (
            await db.PipelineRuns.CountAsync(r => r.ProjectId == created.Id, Ct),
            await db.Jobs.CountAsync(j => j.ProjectId == created.Id, Ct)));
        Assert.Equal((0, 0), (runs, jobs));
    }

    [Fact]
    public async Task FR441_import_creates_an_empty_user_pack_an_unknown_pack_is_NOT_FOUND_and_anonymous_is_401()
    {
        using var owner = await ApiSession.RegisterAsync(factory);

        // FR-462 (M90): an import source starts as an empty user pack; the client then uploads to …/pack/import.
        var imported = await ProjectApi.ReadAsync<ProjectDto>(
            await owner.Client.PostAsJsonAsync("/api/engine-projects", new { name = ProjectApi.UniqueName("import"), source = new { type = "import" } }, Ct),
            HttpStatusCode.Created);
        Assert.Equal((PackKind.User, null), (imported.Pack!.Kind, imported.Pack.Slug));
        await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync("/api/engine-projects", new { name = " ", source = new { type = "official", packId = CoachPack.PackId } }, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync("/api/engine-projects", Official("Nope", "no-such-pack"), Ct),
            HttpStatusCode.NotFound, ErrorCodes.NotFound);

        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/engine-projects", Official("Anon"), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR440_the_list_shows_SDLC_projects_by_default_engine_projects_with_kind_engine_and_nothing_for_kind_app()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var engine = await ProjectApi.ReadAsync<ProjectDto>(
            await fixture.Owner.Client.PostAsJsonAsync("/api/engine-projects", Official(ProjectApi.UniqueName("eng")), Ct), HttpStatusCode.Created);

        var sdlc = await ListAsync(fixture.Owner.Client, null);
        Assert.Contains(sdlc.Items, p => p.Id == fixture.Project.Id && p.Kind == ProjectKind.Sdlc);
        Assert.DoesNotContain(sdlc.Items, p => p.Id == engine.Id);

        var engines = await ListAsync(fixture.Owner.Client, "engine");
        var row = Assert.Single(engines.Items);
        Assert.Equal((engine.Id, ProjectKind.Engine, CoachPack.PackId), (row.Id, row.Kind, row.Pack?.Slug));

        Assert.Empty((await ListAsync(fixture.Owner.Client, "app")).Items);
    }

    [Fact]
    public async Task FR442_git_stack_deployment_and_SDLC_lifecycle_endpoints_are_PROJECT_KIND_MISMATCH_for_an_engine_project_while_general_members_and_llm_work()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(factory, CoachPack.PackId);
        var owner = fixture.Owner.Client;

        foreach (var path in new[] { "/git/pull-request", "/stack", "/settings/deployment", "/deployments", "/migrations", "/settings/deployment/env", "/versions", "/artifacts", "/gates", "/runs", "/releases", "/rollbacks", "/checkpoints" })
        {
            await Problems.AssertAsync(await owner.GetAsync($"{fixture.Path}{path}", Ct), HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        }

        await Problems.AssertAsync(
            await ProjectApi.PatchAsync(owner, $"{fixture.Path}/settings/git", new { defaultBranch = "main" }),
            HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        await Problems.AssertAsync(await owner.PostAsync($"{fixture.Path}/settings/git/test", null, Ct), HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);

        // Someone who can't see the project learns nothing from the check.
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync($"{fixture.Path}/stack", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"{fixture.Path}/settings/llm", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"{fixture.Path}/members", Ct)).StatusCode);
        var renamed = await ProjectApi.ReadAsync<ProjectDto>(await ProjectApi.PatchAsync(owner, fixture.Path, new { description = "Spring block" }));
        Assert.Equal("Spring block", renamed.Description);
    }

    [Fact]
    public async Task FR442_an_SDLC_project_keeps_its_stack_endpoint()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        Assert.NotEqual(HttpStatusCode.Conflict, (await fixture.Owner.Client.GetAsync($"{fixture.Path}/stack", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR443_4_101_runs_schedules_and_webhooks_start_only_in_a_project_of_the_pipelines_kind_and_pack()
    {
        await using var app = FixtureLinearApp.Create(factory);
        using var sdlc = await ProjectApi.FixtureAsync(app);
        using var coach = await ProjectApi.EngineFixtureAsync(app, CoachPack.PackId);
        using var linear = await ProjectApi.EngineFixtureAsync(app, FixtureLinearPack.PipelineId);
        object Start(string pipelineId) => new { pipelineId, approvalMode = "advisory", inputs = new { brief = new { topic = "Tides" } } };

        // An engine pipeline in an SDLC project; another pack's pipeline in an engine project; the SDLC in an engine project.
        await Problems.AssertAsync(
            await sdlc.Owner.Client.PostAsJsonAsync($"{sdlc.Path}/pipeline-runs", Start(FixtureLinearPack.PipelineId), Ct),
            HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        await Problems.AssertAsync(
            await coach.Owner.Client.PostAsJsonAsync($"{coach.Path}/pipeline-runs", Start(FixtureLinearPack.PipelineId), Ct),
            HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        await Problems.AssertAsync(
            await linear.Owner.Client.PostAsJsonAsync($"{linear.Path}/pipeline-runs", new { pipelineId = SdlcPack.PipelineId }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        await Problems.AssertAsync(
            await sdlc.Owner.Client.PostAsJsonAsync($"{sdlc.Path}/pipeline-schedules", new { pipelineId = FixtureLinearPack.PipelineId, cron = "0 6 * * 1", timezone = "UTC" }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        await Problems.AssertAsync(
            await sdlc.Owner.Client.PostAsJsonAsync($"{sdlc.Path}/pipeline-webhooks", new { pipelineId = FixtureLinearPack.PipelineId }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);

        // The pipeline in an engine project of its own pack starts.
        await ProjectApi.ReadAsync<Tevrin.Engine.Api.PipelineRunDto>(
            await linear.Contributor.Client.PostAsJsonAsync($"{linear.Path}/pipeline-runs", Start(FixtureLinearPack.PipelineId), Ct),
            HttpStatusCode.Created);
    }

    private static async Task<PagedResult<ProjectSummaryDto>> ListAsync(HttpClient client, string? kind) =>
        await ProjectApi.ReadAsync<PagedResult<ProjectSummaryDto>>(
            await client.GetAsync(kind is null ? "/api/projects?limit=100" : $"/api/projects?limit=100&kind={kind}", Ct));
}
