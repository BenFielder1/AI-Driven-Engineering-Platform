using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-277, FR-292 (data side), FR-614, D-0.7.0-28: SDLC pipeline runs: the run is the Build project's only state (FR-614
/// removed the dual write and the lazy run creation), its links, and the stored definition the runs are pinned to. FR-435
/// removed the start-up backfill and its tests (D-1.0.0-48).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class PipelineRunTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private LoadedPipelineDefinition Sdlc => SdlcRunDefinition.Current(factory.Services.GetRequiredService<PipelineRegistryHost>());

    [Fact]
    public async Task FR614_a_lifecycle_write_changes_only_the_run_and_a_project_without_a_run_is_not_given_one()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.ProjectRequest);
        Ok(await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id));

        // The retired projects columns are not written: a project created since PR 4 has them null (the review cycle takes its column default).
        var retired = await RetiredColumnsAsync(id);
        Assert.Equal((null, null, null, 0), retired);
        var run = Assert.Single(await RunsAsync(id));
        Assert.Equal(("specification", "active", 2), (run.CurrentStage, run.PackStatus, run.Checkpoint));

        // A project whose run was removed gets no run back (no lazy backfill): the start-up check reports it instead.
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Database.ExecuteSqlAsync($"UPDATE state_transitions SET pipeline_run_id = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE approval_gates SET pipeline_run_id = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE agent_runs SET pipeline_run_id = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE artifacts SET pipeline_run_id = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"DELETE FROM stage_executions WHERE pipeline_run_id IN (SELECT id FROM pipeline_runs WHERE project_id = {id})", Ct);
            await db.Database.ExecuteSqlAsync($"DELETE FROM pipeline_runs WHERE project_id = {id}", Ct);
        });
        var missing = await ProjectApi.WithDbAsync(factory, db => BuildRuns.WithoutRunAsync(db, 1000, Ct));
        Assert.Contains(id, missing.Ids);

        // An edit that doesn't touch the state still works; a move or an approval mode change is a 409 INVALID_STATE, not a 500.
        Ok(await ProjectApi.PatchAsync(fixture.Owner.Client, fixture.Path, new { name = ProjectApi.UniqueName("renamed") }));
        await Problems.AssertAsync(await ProjectApi.PatchAsync(fixture.Owner.Client, fixture.Path, new { approvalMode = "strict" }), HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        await Problems.AssertAsync(await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id), HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        Assert.Empty(await RunsAsync(id));
    }

    [Fact]
    public async Task FR615_the_start_up_check_reports_only_Build_projects_engine_and_app_projects_have_no_SDLC_run()
    {
        using var engine = await ProjectApi.EngineFixtureAsync(factory, "coach");
        var app = await ProjectApi.WithDbAsync(factory, async db =>
        {
            var packId = (await db.Projects.AsNoTracking().SingleAsync(p => p.Id == engine.Project.Id, Ct)).PackId;
            var row = new Project
            {
                Name = ProjectApi.UniqueName("app"),
                Slug = $"app-{Guid.NewGuid():N}",
                Kind = ProjectKind.App,
                PackId = packId,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Projects.Add(row);
            await db.SaveChangesAsync(Ct);
            return row.Id;
        });

        var missing = await ProjectApi.WithDbAsync(factory, db => BuildRuns.WithoutRunAsync(db, int.MaxValue, Ct));

        Assert.DoesNotContain(engine.Project.Id, missing.Ids);
        Assert.DoesNotContain(app, missing.Ids);
    }

    [Fact]
    public async Task FR292_the_run_equals_the_project_after_create_advance_gate_rollback_and_new_version()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory, initialVersion: "1.0.0");
        var id = fixture.Project.Id;
        var created = await AssertInSyncAsync(id);
        Assert.Equal(("refinement", "active", GenericRunStatus.Active, 1, Sdlc.Hash), (created.CurrentStage, created.PackStatus, created.Status, created.Checkpoint, created.DefinitionHash));
        Assert.Equal(PipelineTransitionKinds.Start, Assert.Single(await LifecycleSeed.TransitionsAsync(factory, id)).Kind);

        // Advance: refinement → specification.
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.ProjectRequest);
        Ok(await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id));
        var advanced = await AssertInSyncAsync(id);
        Assert.Equal(("specification", 2), (advanced.CurrentStage, advanced.Checkpoint));
        Assert.Equal(PipelineTransitionKinds.Advance, (await LifecycleSeed.TransitionsAsync(factory, id))[^1].Kind);

        // Advisory mode: the advance needs a spec_approval gate, then approving it enters planning.
        await LifecycleSeed.SetProjectAsync(factory, id, Phase.Specification, 2, ApprovalMode.Advisory);
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.TechnicalSpecification, projectVersionAtCreation: 2);
        Ok(await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id));
        var gate = Assert.Single(await LifecycleSeed.GatesAsync(factory, id));
        Assert.Equal(ApprovalMode.Advisory, (await AssertInSyncAsync(id)).ApprovalMode);
        Ok(await LifecycleSeed.DecideAsync(fixture.Owner.Client, id, gate.Id, "approve"));
        var planning = await AssertInSyncAsync(id);
        Assert.Equal(("planning", 3), (planning.CurrentStage, planning.Checkpoint));

        // Rollback to checkpoint 2.
        Ok(await fixture.Owner.Client.PostAsJsonAsync($"/api/projects/{id}/rollback", new { targetCheckpoint = 2, reason = "Back to the spec" }, Ct));
        var rolledBack = await AssertInSyncAsync(id);
        Assert.Equal(("specification", "rolled_back", 2), (rolledBack.CurrentStage, rolledBack.PackStatus, rolledBack.Checkpoint));
        Assert.Equal(PipelineTransitionKinds.Rollback, (await LifecycleSeed.TransitionsAsync(factory, id))[^1].Kind);

        // Released (written through the context, like the release job), then a new version starts a new run.
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            var version = await db.ReleaseVersions.SingleAsync(v => v.ProjectId == id, Ct);
            version.Status = ReleaseVersionStatus.Released;
            version.Tag = "v1.0.0";
            version.ReleasedAt = DateTimeOffset.UtcNow;
            var project = await db.Projects.SingleAsync(p => p.Id == id, Ct);
            var build = await BuildStateSeed.MoveAsync(factory, db, id, new LifecycleState(Phase.Release, ProjectStatus.Released, 2));
            Assert.Equal(2, build.Checkpoint);
            project.ReleasedVersion = "1.0.0";
            project.DevelopmentVersion = null;
            await db.SaveChangesAsync(Ct);
        });
        var released = await AssertInSyncAsync(id);
        Assert.Equal((GenericRunStatus.Completed, true), (released.Status, released.CompletedAt is not null));

        Ok(await fixture.Owner.Client.PostAsJsonAsync($"/api/projects/{id}/versions", new { version = "1.1.0", request = "Add CSV export" }, Ct));

        var current = await AssertInSyncAsync(id);
        var runs = await RunsAsync(id);
        Assert.Equal(2, runs.Count);
        Assert.Equal((released.Id, GenericRunStatus.Completed), (runs[0].Id, runs[0].Status));
        Assert.Equal((runs[1].Id, "refinement", "active", GenericRunStatus.Active, 1, 0, Sdlc.Hash),
            (current.Id, current.CurrentStage, current.PackStatus, current.Status, current.Checkpoint, current.Iterations["review"], current.DefinitionHash));
        var start = (await LifecycleSeed.TransitionsAsync(factory, id))[^1];
        Assert.Equal((PipelineTransitionKinds.Start, (Guid?)current.Id), (start.Kind, start.PipelineRunId));
    }

    [Fact]
    public async Task FR277_the_definition_is_stored_once_and_its_canonical_JSON_reproduces_the_hash()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var hash = Sdlc.Hash!;

        var (stored, run) = await ProjectApi.WithDbAsync(factory, async db =>
        {
            var record = await db.PipelineDefinitions.AsNoTracking().SingleAsync(d => d.Hash == hash, Ct);
            var created = await db.PipelineRuns.AsNoTracking().SingleAsync(r => r.ProjectId == fixture.Project.Id, Ct);
            return (record, created);
        });
        Assert.Equal((SdlcPack.PipelineId, SdlcPack.PackId, Sdlc.Definition!.Version, hash), (stored.PipelineId, stored.PackId, stored.Version, run.DefinitionHash));

        // jsonb hands back the same JSON, not the same bytes: read it with a JSON reader and re-canonicalise.
        Assert.Equal(hash, StoredDefinitions.HashOf(stored.CanonicalJson));
        using (var json = JsonDocument.Parse(stored.CanonicalJson))
        {
            Assert.Equal(SdlcPack.PipelineId, json.RootElement.GetProperty("pipeline").GetString());
        }

        // A second first use (another replica) changes nothing: one row, never updated.
        await ProjectApi.WithDbAsync(factory, db => StoredDefinitions.StoreAsync(db, Sdlc, DateTimeOffset.UtcNow.AddDays(1), Ct));
        using var second = await ProjectApi.FixtureAsync(factory);
        var rows = await ProjectApi.WithDbAsync(factory, db => db.PipelineDefinitions.AsNoTracking().Where(d => d.Hash == hash).ToListAsync(Ct));
        Assert.Equal(stored.CreatedAt, Assert.Single(rows).CreatedAt);
    }

    // ---------- helpers ----------

    private static void Ok(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {response.Content.ReadAsStringAsync().GetAwaiter().GetResult()}");

    /// <summary>FR-615: the retired lifecycle columns of the project row (phase, status, checkpoint, review cycle).</summary>
    private Task<(string?, string?, int?, int?)> RetiredColumnsAsync(Guid id) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            var connection = db.Database.GetDbConnection();
            await db.Database.OpenConnectionAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT current_phase, status, checkpoint, review_cycle FROM projects WHERE id = '{id}'";
            await using var reader = await command.ExecuteReaderAsync(Ct);
            Assert.True(await reader.ReadAsync(Ct));
            return (
                reader.IsDBNull(0) ? null : reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2),
                reader.IsDBNull(3) ? (int?)null : reader.GetInt32(3));
        });

    private Task<List<PipelineRun>> RunsAsync(Guid id) =>
        ProjectApi.WithDbAsync(factory, db => db.PipelineRuns.AsNoTracking().Where(r => r.ProjectId == id).OrderBy(r => r.StartedAt).ThenBy(r => r.Id).ToListAsync(Ct));

    private sealed record Link(string Table, Guid RowId, Guid? ReleaseVersionId, Guid? RunId);

    private Task<List<Link>> LinksAsync(Guid id) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            var transitions = await db.StateTransitions.AsNoTracking().Where(t => t.ProjectId == id)
                .Select(t => new Link("state_transitions", t.Id, t.ReleaseVersionId, t.PipelineRunId)).ToListAsync(Ct);
            var gates = await db.ApprovalGates.AsNoTracking().Where(g => g.ProjectId == id)
                .Select(g => new Link("approval_gates", g.Id, g.ReleaseVersionId, g.PipelineRunId)).ToListAsync(Ct);
            var agentRuns = await db.AgentRuns.AsNoTracking().Where(r => r.ProjectId == id)
                .Select(r => new Link("agent_runs", r.Id, r.ReleaseVersionId, r.PipelineRunId)).ToListAsync(Ct);
            var artifacts = await db.Artifacts.AsNoTracking().Where(a => a.ProjectId == id)
                .Select(a => new Link("artifacts", a.Id, a.ReleaseVersionId, a.PipelineRunId)).ToListAsync(Ct);
            return transitions.Concat(gates).Concat(agentRuns).Concat(artifacts)
                .OrderBy(l => l.Table, StringComparer.Ordinal).ThenBy(l => l.RowId).ToList();
        });

    /// <summary>The run of the project's current release version is what the project reads back (FR-614: its only state), its
    /// generic status follows the pack status, no other run is open, and every transition, gate, agent run and artifact of the
    /// project points at the run of its release version.</summary>
    private async Task<PipelineRun> AssertInSyncAsync(Guid id)
    {
        var project = await LifecycleSeed.ProjectAsync(factory, id);
        var runs = await RunsAsync(id);
        var run = Assert.Single(runs, r => r.SubjectId == project.CurrentReleaseVersionId);
        Assert.Equal(
            (project.CurrentPhase.ToWire(), project.Status.ToWire(), project.Checkpoint, project.ApprovalMode, project.ReviewCycle),
            (run.CurrentStage, run.PackStatus, run.Checkpoint, run.ApprovalMode, run.Iterations["review"]));
        Assert.Equal(project.Status == ProjectStatus.Released ? GenericRunStatus.Completed : GenericRunStatus.Active, run.Status);
        Assert.DoesNotContain(runs, r => r.Id != run.Id && r.Status == GenericRunStatus.Active);

        var byVersion = runs.ToDictionary(r => r.SubjectId!.Value, r => r.Id);
        Assert.All(await LinksAsync(id), l => Assert.Equal(byVersion[l.ReleaseVersionId!.Value], l.RunId));
        return run;
    }
}
