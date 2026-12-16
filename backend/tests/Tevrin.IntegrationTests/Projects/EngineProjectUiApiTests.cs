using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Packs;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Common;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Careers;
using Tevrin.Packs.Coach;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-441, FR-444, FR-445, FR-448 (1.0.0 M87): the additive APIs the engine project pages use: the official pack
/// catalogue, pending-gate counts on the projects list, the SDLC project's moved-to engine projects, and the gate inbox's
/// project kind.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class EngineProjectUiApiTests(TevrinApiFactory factory)
{
    private const string SeededGateType = "fr448_review";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR441_the_pack_catalogue_lists_official_packs_with_their_pipelines_but_never_the_SDLC()
    {
        using var user = await ApiSession.RegisterAsync(factory);

        var official = await ProjectApi.ReadAsync<List<PackSummaryDto>>(await user.Client.GetAsync("/api/packs?kind=official", Ct));
        var byDefault = await ProjectApi.ReadAsync<List<PackSummaryDto>>(await user.Client.GetAsync("/api/packs", Ct));

        var coach = Assert.Single(official, p => p.Slug == CoachPack.PackId);
        Assert.Equal("Impulse coaching", coach.Title);
        Assert.Contains(coach.Pipelines, p => p.Id == CoachPack.PipelineId);
        var careers = Assert.Single(official, p => p.Slug == CareersPack.PackId);
        Assert.Contains(careers.Pipelines, p => p.Id == CareersPack.ApplicationPipelineId);
        Assert.DoesNotContain(official, p => p.Slug == SdlcPack.PackId);
        Assert.DoesNotContain(official.SelectMany(p => p.Pipelines), p => p.Id == SdlcPack.PipelineId);
        Assert.Equal(official.Select(p => p.Id), byDefault.Select(p => p.Id));
    }

    [Fact]
    public async Task FR441_user_packs_are_empty_until_PR_3_an_unknown_kind_is_VALIDATION_and_anonymous_is_401()
    {
        using var user = await ApiSession.RegisterAsync(factory);

        Assert.Empty(await ProjectApi.ReadAsync<List<PackSummaryDto>>(await user.Client.GetAsync("/api/packs?kind=user", Ct)));
        await Problems.AssertAsync(await user.Client.GetAsync("/api/packs?kind=nope", Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/packs", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR445_an_engine_project_row_counts_its_pending_run_gates_as_the_KPI_row_does()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(factory, CoachPack.PackId);
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await SeedGateAsync(db, fixture.Project.Id, CoachPack.PipelineId, GateStatus.Pending);
            await SeedGateAsync(db, fixture.Project.Id, CoachPack.PipelineId, GateStatus.Pending);
            await SeedGateAsync(db, fixture.Project.Id, CoachPack.PipelineId, GateStatus.Approved);
        });

        var row = Assert.Single((await ProjectApi.ReadAsync<PagedResult<ProjectSummaryDto>>(
            await fixture.Viewer.Client.GetAsync("/api/projects?kind=engine&limit=100", Ct))).Items);
        var kpis = await ProjectApi.ReadAsync<ProjectKpisDto>(await fixture.Viewer.Client.GetAsync("/api/projects/kpis?kind=engine", Ct));

        Assert.Equal((fixture.Project.Id, 2), (row.Id, row.PendingGates));
        Assert.Equal(row.PendingGates, kpis.AwaitingGates);
    }

    [Fact]
    public async Task FR445_an_SDLC_project_with_no_pending_gates_shows_zero()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        var row = Assert.Single((await ProjectApi.ReadAsync<PagedResult<ProjectSummaryDto>>(
            await fixture.Owner.Client.GetAsync("/api/projects?limit=100", Ct))).Items, p => p.Id == fixture.Project.Id);

        Assert.Equal(0, row.PendingGates);
    }

    [Fact]
    public async Task FR444_FR447_an_SDLC_project_lists_the_engine_projects_its_runs_moved_into_that_the_caller_can_see()
    {
        using var impulse = await ProjectApi.FixtureAsync(factory);
        var id = impulse.Project.Id;
        await ProjectApi.WithDbAsync(factory, db => SeedGateAsync(db, id, CoachPack.PipelineId, GateStatus.Approved));
        var scopes = EngineProjectMoveRunner.ScopesFrom(factory.Services.GetRequiredService<PipelineRegistry>());
        var move = Assert.Single(
            await ProjectApi.WithDbAsync(factory, db => EngineProjectMoveRunner.RunAsync(db, scopes, DateTimeOffset.UtcNow, Ct)),
            m => m.SourceProjectId == id);

        // The Viewer leaves the moved project, so it is hidden from them.
        await ProjectApi.WithDbAsync(factory, db => db.ProjectMembers
            .Where(m => m.ProjectId == move.EngineProjectId && m.UserId == impulse.Viewer.User!.Id)
            .ExecuteDeleteAsync(Ct));

        var owners = await ProjectApi.ReadAsync<ProjectDto>(await impulse.Owner.Client.GetAsync(impulse.Path, Ct));
        var moved = Assert.Single(owners.MovedTo);
        Assert.Equal((move.EngineProjectId, $"{impulse.Project.Name} · Impulse coaching", CoachPack.PackId), (moved.Id, moved.Name, moved.PackId));
        Assert.Empty((await ProjectApi.ReadAsync<ProjectDto>(await impulse.Viewer.Client.GetAsync(impulse.Path, Ct))).MovedTo);
        Assert.Empty((await ProjectApi.ReadAsync<ProjectDto>(await impulse.Owner.Client.GetAsync($"/api/projects/{move.EngineProjectId}", Ct))).MovedTo);

        // PATCH answers with the same list, and the moved name can be saved unchanged (it fits the edit limit).
        var patched = await ProjectApi.ReadAsync<ProjectDto>(await ProjectApi.PatchAsync(impulse.Owner.Client, impulse.Path, new { approvalMode = "strict" }));
        Assert.Equal(owners.MovedTo, patched.MovedTo);
        var engine = await ProjectApi.ReadAsync<ProjectDto>(
            await ProjectApi.PatchAsync(impulse.Owner.Client, $"/api/projects/{move.EngineProjectId}", new { name = moved.Name }));
        Assert.Equal(moved.Name, engine.Name);
    }

    [Fact]
    public async Task FR441_FR442_engine_project_names_have_the_SDLC_create_and_edit_limit()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        object Create(int length) => new { name = new string('n', length), source = new { type = "official", packId = CoachPack.PackId } };

        await Problems.AssertAsync(await owner.Client.PostAsJsonAsync("/api/engine-projects", Create(101), Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        var created = await ProjectApi.ReadAsync<ProjectDto>(await owner.Client.PostAsJsonAsync("/api/engine-projects", Create(100), Ct), HttpStatusCode.Created);
        Assert.Equal(100, created.Name.Length);
        await Problems.AssertAsync(
            await ProjectApi.PatchAsync(owner.Client, $"/api/projects/{created.Id}", new { name = new string('m', 101) }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR448_inbox_rows_carry_the_name_and_kind_of_SDLC_and_engine_projects()
    {
        using var sdlc = await ProjectApi.FixtureAsync(factory);
        using var engine = await ProjectApi.EngineFixtureAsync(factory, CoachPack.PackId);
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await SeedGateAsync(db, sdlc.Project.Id, SdlcPack.PipelineId, GateStatus.Pending, useExistingRun: true);
            await SeedGateAsync(db, engine.Project.Id, CoachPack.PipelineId, GateStatus.Pending);
        });
        await ProjectApi.AddMemberInDbAsync(factory, engine.Project.Id, sdlc.Owner.User!.Id, Tevrin.Domain.Access.ProjectRole.Viewer);

        var page = await ProjectApi.ReadAsync<PipelineGateInboxPageDto>(
            await sdlc.Owner.Client.GetAsync(new Uri($"/api/pipeline-gates?gateType={SeededGateType}&limit=200", UriKind.Relative), Ct));

        var sdlcRow = Assert.Single(page.Items, i => i.Gate.ProjectId == sdlc.Project.Id);
        var engineRow = Assert.Single(page.Items, i => i.Gate.ProjectId == engine.Project.Id);
        Assert.Equal((sdlc.Project.Name, ProjectKind.Sdlc, SdlcPack.PipelineId), (sdlcRow.ProjectName, sdlcRow.ProjectKind, sdlcRow.PipelineId));
        Assert.Equal((engine.Project.Name, ProjectKind.Engine, CoachPack.PipelineId), (engineRow.ProjectName, engineRow.ProjectKind, engineRow.PipelineId));
        Assert.False(engineRow.CanDecide);
        Assert.DoesNotContain((await ProjectApi.ReadAsync<PipelineGateInboxPageDto>(
            await engine.Outsider.Client.GetAsync(new Uri($"/api/pipeline-gates?gateType={SeededGateType}&limit=200", UriKind.Relative), Ct))).Items,
            i => i.Gate.ProjectId == engine.Project.Id);
    }

    /// <summary>
    /// A run of <paramref name="pipelineId"/> on the project (or, with <paramref name="useExistingRun"/>, its active SDLC run)
    /// with one gate of <see cref="SeededGateType"/> in <paramref name="status"/>.
    /// </summary>
    private async Task SeedGateAsync(TevrinDbContext db, Guid projectId, string pipelineId, GateStatus status, bool useExistingRun = false)
    {
        var now = DateTimeOffset.UtcNow;
        Guid runId;
        if (useExistingRun)
        {
            runId = await db.PipelineRuns.AsNoTracking()
                .Where(r => r.ProjectId == projectId && r.PipelineId == pipelineId)
                .Select(r => r.Id)
                .FirstAsync(Ct);
        }
        else
        {
            var run = new PipelineRun
            {
                ProjectId = projectId,
                PipelineId = pipelineId,
                DefinitionHash = await ProjectApi.SdlcDefinitionHashAsync(factory, db),
                CurrentStage = "review",
                PackStatus = "waiting",
                Status = GenericRunStatus.Active,
                ApprovalMode = ApprovalMode.Advisory,
                StartedAt = now,
            };
            db.PipelineRuns.Add(run);
            runId = run.Id;
        }

        db.ApprovalGates.Add(new ApprovalGate
        {
            ProjectId = projectId,
            PipelineRunId = runId,
            Type = SeededGateType,
            Status = status,
            DecidedAt = status == GateStatus.Pending ? null : now,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(Ct);
    }
}
