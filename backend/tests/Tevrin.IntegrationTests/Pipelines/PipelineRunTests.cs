using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-277, FR-292 (data side), FR-294, D-0.7.0-28: SDLC pipeline runs: the lazy run creation for a project without runs, the
/// dual write that keeps the run equal to the project, and the stored definition the runs are pinned to. FR-435 removed the
/// start-up backfill and its tests (D-1.0.0-48).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class PipelineRunTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private LoadedPipelineDefinition Sdlc => SdlcRunDefinition.Current(factory.Services.GetRequiredService<PipelineRegistryHost>());

    [Fact]
    public async Task D_0_7_0_28_a_project_without_runs_gets_them_on_its_next_lifecycle_write()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        await MakeLegacyAsync(id);
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.ProjectRequest);

        Ok(await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id));

        // The run is created and follows the project, and the new transition is linked to it.
        var project = await LifecycleSeed.ProjectAsync(factory, id);
        var run = Assert.Single(await RunsAsync(id));
        Assert.Equal(("specification", 2, project.CurrentReleaseVersionId), (run.CurrentStage, run.Checkpoint, run.SubjectId));
        Assert.Equal(run.Id, (await LifecycleSeed.TransitionsAsync(factory, id))[^1].PipelineRunId);
    }

    [Fact]
    public async Task D_0_7_0_28_dual_write_never_conflicts_on_a_stale_run()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        var versionId = (await LifecycleSeed.ProjectAsync(factory, id)).CurrentReleaseVersionId;

        // Scope A (a job) saves an agent run, which reads its run for the link.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        db.AgentRuns.Add(new AgentRun
        {
            ProjectId = id,
            ReleaseVersionId = versionId,
            Agent = SdlcAgents.IdeaRefinement,
            Stage = Phase.Refinement.ToWire(),
            Provider = LlmProvider.Fake,
            Model = "fake",
            PromptVersion = "1",
            Status = AgentRunStatus.Running,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);

        // Another scope (a user) changes the project, so its run's xmin moves on.
        Ok(await ProjectApi.PatchAsync(fixture.Owner.Client, fixture.Path, new { approvalMode = "strict" }));

        // Scope A then loads and saves the project: the dual write loads the run fresh and doesn't conflict.
        var project = await db.Projects.SingleAsync(p => p.Id == id, Ct);
        project.ReviewCycle = 1;
        await db.SaveChangesAsync(Ct);
        project.ExtraReviewCycles = 1;
        await db.SaveChangesAsync(Ct);

        var run = await AssertInSyncAsync(id);
        Assert.Equal((ApprovalMode.Strict, 1), (run.ApprovalMode, run.Iterations["review"]));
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
            project.CurrentPhase = Phase.Release;
            project.Status = ProjectStatus.Released;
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
    public async Task FR292_a_run_that_lags_the_project_does_not_change_the_decision_and_the_next_project_save_re_syncs_it()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        await AssertInSyncAsync(id);

        // A write outside the dual write (a 0.6.1 replica, raw SQL) moves the project on; its run stays at refinement 1.
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.ProjectRequest);
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.TechnicalSpecification, projectVersionAtCreation: 2);
        await LifecycleSeed.SetProjectAsync(factory, id, Phase.Specification, 2, ApprovalMode.Autonomous);
        var lagging = Assert.Single(await RunsAsync(id));
        Assert.Equal(("refinement", 1), (lagging.CurrentStage, lagging.Checkpoint));

        // A refused advance decides from the project's copy (entering planning, not specification), writes nothing and
        // raises no CONFLICT: the run still lags.
        await ProjectApi.WithDbAsync(factory, db => db.Artifacts
            .Where(a => a.ProjectId == id && a.Type == SdlcArtifacts.TechnicalSpecification)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, ArtifactStatus.Draft), Ct));
        var refused = await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id);
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"PHASE_PRECONDITION_FAILED\"", body, StringComparison.Ordinal);
        Assert.Contains("Can't enter planning", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"CONFLICT\"", body, StringComparison.Ordinal);
        var stillLagging = Assert.Single(await RunsAsync(id));
        Assert.Equal(("refinement", 1), (stillLagging.CurrentStage, stillLagging.Checkpoint));
        await ProjectApi.WithDbAsync(factory, db => db.Artifacts
            .Where(a => a.ProjectId == id && a.Type == SdlcArtifacts.TechnicalSpecification)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, ArtifactStatus.Locked), Ct));

        Ok(await LifecycleSeed.AdvanceAsync(fixture.Contributor.Client, id));

        // The decision used the project's copy (specification 2 → planning 3), and its save re-synced the run.
        var run = await AssertInSyncAsync(id);
        Assert.Equal(("planning", "active", 3), (run.CurrentStage, run.PackStatus, run.Checkpoint));
        var transition = (await LifecycleSeed.TransitionsAsync(factory, id))[^1];
        Assert.Equal((Phase.Specification, Phase.Planning, 3), (transition.FromPhase!.Value, transition.ToPhase, transition.Checkpoint));
        Assert.Contains(factory.Logs.Entries, e =>
            e.Level == Microsoft.Extensions.Logging.LogLevel.Information
            && e.Message.Contains($"Pipeline run of project {id} is at refinement/active checkpoint 1, the project at specification/active checkpoint 2", StringComparison.Ordinal));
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

    /// <summary>The project as a 0.6.1 build left it: no runs, no links.</summary>
    private Task MakeLegacyAsync(Guid id) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Database.ExecuteSqlAsync($"UPDATE state_transitions SET pipeline_run_id = NULL, kind = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE approval_gates SET pipeline_run_id = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE agent_runs SET pipeline_run_id = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE artifacts SET pipeline_run_id = NULL WHERE project_id = {id}", Ct);
            await db.Database.ExecuteSqlAsync($"DELETE FROM pipeline_runs WHERE project_id = {id}", Ct);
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

    /// <summary>The run of the project's current release version equals the project (FR-292), no other run is open, and every
    /// transition, gate, agent run and artifact of the project points at the run of its release version.</summary>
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
