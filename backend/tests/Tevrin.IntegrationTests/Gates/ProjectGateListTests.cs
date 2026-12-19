using System.Net;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Gates;

/// <summary>FR-611 (1.1.0): <c>GET /api/projects/{id}/pipeline-gates</c>, the gates of every run of a project in one request.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class ProjectGateListTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR611_A_project_lists_the_gates_of_every_run_newest_first_with_unlinked_gates_on_their_version_s_run()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        var current = await LifecycleSeed.AddGateAsync(factory, id, SdlcGates.PreRelease);
        var unlinked = await LifecycleSeed.AddGateAsync(factory, id, SdlcGates.PlanApproval, createdAt: DateTimeOffset.UtcNow.AddHours(-1));
        await ProjectApi.WithDbAsync(factory, db => db.ApprovalGates.Where(g => g.Id == unlinked.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.PipelineRunId, (Guid?)null), Ct));
        var (currentRun, releasedRun, earlierId) = await ProjectApi.WithDbAsync(factory, async db =>
        {
            var sdlcRun = await db.PipelineRuns.AsNoTracking().SingleAsync(r => r.ProjectId == id && r.SubjectId == fixture.Project.ReleaseVersionId, Ct);
            var released = new Domain.Entities.ReleaseVersion
            {
                ProjectId = id,
                Version = "0.0.9",
                Status = Domain.Entities.ReleaseVersionStatus.Released,
                Tag = "v0.0.9",
                Request = "Earlier release",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-7),
                ReleasedAt = DateTimeOffset.UtcNow.AddDays(-6),
            };
            db.ReleaseVersions.Add(released);
            var run = new Tevrin.Engine.Domain.Entities.PipelineRun
            {
                ProjectId = id,
                PipelineId = sdlcRun.PipelineId,
                DefinitionHash = sdlcRun.DefinitionHash,
                SubjectId = released.Id,
                CurrentStage = "release",
                PackStatus = "released",
                Status = GenericRunStatus.Completed,
                ApprovalMode = sdlcRun.ApprovalMode,
                StartedAt = DateTimeOffset.UtcNow.AddDays(-7),
                CompletedAt = DateTimeOffset.UtcNow.AddDays(-6),
            };
            db.PipelineRuns.Add(run);
            var earlier = new Tevrin.Engine.Domain.Entities.ApprovalGate
            {
                ProjectId = id,
                ReleaseVersionId = released.Id,
                PipelineRunId = run.Id,
                Type = SdlcGates.SpecApproval,
                Status = GateStatus.Approved,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-6),
                DecidedAt = DateTimeOffset.UtcNow.AddDays(-6),
            };
            db.ApprovalGates.Add(earlier);
            await db.SaveChangesAsync(Ct);
            return (sdlcRun.Id, run.Id, earlier.Id);
        });

        var all = await ProjectApi.ReadAsync<List<PipelineGateDto>>(await GetAsync(fixture.Viewer.Client, $"/api/projects/{id}/pipeline-gates"));
        var pending = await ProjectApi.ReadAsync<List<PipelineGateDto>>(await GetAsync(fixture.Viewer.Client, $"/api/projects/{id}/pipeline-gates?status=pending"));
        var newest = await ProjectApi.ReadAsync<List<PipelineGateDto>>(await GetAsync(fixture.Viewer.Client, $"/api/projects/{id}/pipeline-gates?limit=1"));

        Assert.Equal([current.Id, unlinked.Id, earlierId], all.Select(g => g.Id));
        Assert.Equal([currentRun, currentRun, releasedRun], all.Select(g => g.RunId));
        Assert.Equal("Approve to enter release and merge and tag the project branch.", all[0].Reason);
        Assert.NotNull(all[1].Reason); // the unlinked gate keeps its SDLC details
        Assert.Equal([current.Id, unlinked.Id], pending.Select(g => g.Id));
        Assert.Equal([current.Id], newest.Select(g => g.Id));
    }

    [Fact]
    public async Task FR611_The_project_gate_list_is_for_project_viewers_with_valid_filters()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var path = $"/api/projects/{fixture.Project.Id}/pipeline-gates";

        await Problems.AssertAsync(await GetAsync(fixture.Outsider.Client, path), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        using var anonymous = new ApiSession(factory);
        await Problems.AssertAsync(await GetAsync(anonymous.Client, path), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        await Problems.AssertAsync(await GetAsync(fixture.Viewer.Client, $"{path}?status=nope"), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await GetAsync(fixture.Viewer.Client, $"{path}?limit=0"), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await GetAsync(fixture.Viewer.Client, $"{path}?limit=501"), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await GetAsync(fixture.Viewer.Client, $"/api/projects/{Guid.NewGuid()}/pipeline-gates"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Empty(await ProjectApi.ReadAsync<List<PipelineGateDto>>(await GetAsync(fixture.Viewer.Client, path)));
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) => client.GetAsync(new Uri(path, UriKind.Relative), Ct);
}
