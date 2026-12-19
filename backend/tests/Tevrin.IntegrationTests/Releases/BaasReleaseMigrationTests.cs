using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Databases;
using Tevrin.Api.Features.Deployments;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Release;
using Tevrin.Api.Features.Review;
using Tevrin.Api.Jobs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Databases;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure.Agents;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Releases;

/// <summary>
/// FR-153, §4.21 "When migrations run": a Supabase BaaS release applies its migrations to the production database in the
/// release job, before AIDE merges, and records the run on the release; a failed run blocks the merge. Local Git, the Fake
/// LLM, and the Fake Supabase database (its <c>*.test</c> pooler host uses the runner's in-memory history).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class BaasReleaseMigrationTests(TevrinApiFactory factory)
{
    private const string Migration = "supabase/migrations/20261031000000_orders.sql";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WebApplicationFactory<Program> App() =>
        AgentJobs.WithResponders(DeploymentHarness.Fake(factory), new FakeCodeReviewResponder(new FakeCodeReviewScript { ScoresByCycle = [0.93m] }));

    private string WorkingCopy(Guid id) => Path.Combine(factory.WorkspacesRoot, id.ToString("D"));

    /// <summary>A releasable Local project with an available Supabase production database and a migration committed on its branch.</summary>
    private async Task<(ProjectFixture Fixture, string BranchHead, string MainBefore)> ReleasableWithMigrationAsync(WebApplicationFactory<Program> app, string sql)
    {
        var fixture = await ReleaseFlowTests.ReleasableAsync(app);
        var id = fixture.Project.Id;
        await SeedProductionSupabaseAsync(app, id);

        var branch = await ProjectApi.WithDbAsync(app, db => db.ReleaseVersions.AsNoTracking().Where(v => v.ProjectId == id).Select(v => v.BranchName!).SingleAsync(Ct));
        var directory = WorkingCopy(id);
        await TestGit.RunAsync(directory, Ct, "checkout", "-q", branch);
        var file = Path.Combine(directory, Migration.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, sql, Ct);
        await TestGit.RunAsync(directory, Ct, "add", Migration);
        await TestGit.RunAsync(directory, Ct, "commit", "-q", "-m", "Add the orders migration");
        return (fixture, await TestGit.RunAsync(directory, Ct, "rev-parse", branch), await TestGit.RunAsync(directory, Ct, "rev-parse", "main"));
    }

    /// <summary>An available Supabase production database (the Fake <c>*.test</c> pooler host: the runner's in-memory history).</summary>
    internal static async Task SeedProductionSupabaseAsync(WebApplicationFactory<Program> app, Guid id)
    {
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            var secrets = scope.ServiceProvider.GetRequiredService<ManagedDatabaseSecrets>();
            var now = DateTimeOffset.UtcNow;
            var row = new ManagedDatabase
            {
                ProjectId = id,
                Environment = DeploymentEnvironment.Production,
                Provider = ManagedDatabaseProvider.Supabase,
                ResourceId = "abcd",
                Status = ManagedDatabaseStatus.Available,
                CreatedAt = now,
                UpdatedAt = now,
            };
            secrets.SetConnection(row, new ManagedDatabaseConnection
            {
                SupabaseRef = "abcd",
                PoolerHost = $"aws-0-{id:N}.pooler.supabase.test",
                PoolerUser = "postgres.abcd",
                DatabaseName = "postgres",
            });
            secrets.SetPassword(row, "fake-password");
            db.ManagedDatabases.Add(row);
            await db.SaveChangesAsync(Ct);
        }
    }

    [Fact]
    public async Task FR153_S4_21_A_BaaS_release_applies_its_migrations_to_production_before_the_merge_and_records_the_run()
    {
        var app = App();
        var (fixture, branchHead, _) = await ReleasableWithMigrationAsync(app, "create table orders (id bigint primary key);\n");
        using var _ = fixture;
        var id = fixture.Project.Id;

        await ReleaseFlowTests.ApproveReleaseGateAsync(app, fixture);
        var jobs = await AgentJobs.RunQueuedAsync(app, id);

        Assert.Equal(JobStatus.Succeeded, Assert.Single(jobs, j => j.Type == SdlcJobTypes.Release).Status);
        var release = await ProjectApi.WithDbAsync(app, db => db.Releases.AsNoTracking().SingleAsync(r => r.ProjectId == id, Ct));
        Assert.Equal(ReleaseStatus.Succeeded, release.Status);
        var runs = await ProjectApi.WithDbAsync(app, db => db.DatabaseMigrationRuns.AsNoTracking().Where(r => r.ProjectId == id).OrderBy(r => r.StartedAt).ToListAsync(Ct));
        Assert.Equal(2, runs.Count);
        var run = runs[0];

        // §4.21: no target is set up, so the rollout is migrations-only: its run on the merge commit has nothing left to apply.
        Assert.Equal((MigrationRunStatus.Succeeded, release.MergeCommitSha, (Guid?)release.Id), (runs[1].Status, runs[1].GitSha, runs[1].ReleaseId));
        Assert.Empty(runs[1].Applied);
        Assert.Equal(JobStatus.Succeeded, Assert.Single(jobs, j => j.Type == SdlcJobTypes.ProductionRollout).Status);
        Assert.Empty(await DeploymentHarness.DeploymentsAsync(app, id));
        Assert.Equal(
            (DeploymentEnvironment.Production, MigrationRunStatus.Succeeded, branchHead, (Guid?)release.Id, (Guid?)run.Id),
            (run.Environment, run.Status, run.GitSha, run.ReleaseId, release.MigrationRunId));
        Assert.Equal(["20261031000000"], run.Applied.Select(a => a.Version));
        Assert.True(run.FinishedAt <= release.CompletedAt); // applied before the merge was recorded
        Assert.Equal(branchHead, await TestGit.RunAsync(WorkingCopy(id), Ct, "rev-parse", "main^2"));

        var dto = await ProjectApi.ReadAsync<ReleaseDto>(await fixture.Viewer.Client.GetAsync(new Uri($"{fixture.Path}/releases/latest", UriKind.Relative), Ct));
        Assert.Equal((run.Id, false), (dto.MigrationRunId, dto.MigrationsAppliedNotMerged));
        var listed = await ProjectApi.ReadAsync<List<MigrationRunDto>>(await fixture.Viewer.Client.GetAsync(new Uri($"{fixture.Path}/migrations", UriKind.Relative), Ct));
        Assert.All(listed, r => Assert.Equal(release.Id, r.ReleaseId));
    }

    [Fact]
    public async Task FR153_S4_21_FR155_A_release_that_failed_unmerged_after_its_migrations_applied_says_so_and_the_run_has_its_events()
    {
        var app = App();
        var (fixture, _, _) = await ReleasableWithMigrationAsync(app, "create table orders (id bigint primary key);\n");
        using var _ = fixture;
        var id = fixture.Project.Id;
        await ReleaseFlowTests.ApproveReleaseGateAsync(app, fixture);
        await AgentJobs.RunQueuedAsync(app, id);

        // The pre-merge run applied the file; the migrations-only rollout's run on the merge commit had nothing left.
        Assert.Equal(2, (await LifecycleSeed.EventsAsync(app, id, EventTypes.MigrationRunStarted)).Count);
        var completions = (await LifecycleSeed.EventsAsync(app, id, EventTypes.MigrationRunCompleted)).Select(e => LifecycleSeed.Payload(e.Payload)).ToList();
        Assert.Equal(2, completions.Count);
        var completed = Assert.Single(completions, c => c.GetProperty("applied").GetInt32() == 1);
        Assert.Equal("production", completed.GetProperty("environment").GetString());
        Assert.Single(completions, c => c.GetProperty("applied").GetInt32() == 0);
        Assert.Empty(await LifecycleSeed.EventsAsync(app, id, EventTypes.MigrationRunFailed));

        // The state a closed PR leaves: the migrations were applied, the merge never happened.
        await ProjectApi.WithDbAsync(app, db => db.Releases.Where(r => r.ProjectId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, ReleaseStatus.Failed).SetProperty(r => r.MergeCommitSha, (string?)null), Ct));

        var dto = await ProjectApi.ReadAsync<ReleaseDto>(await fixture.Viewer.Client.GetAsync(new Uri($"{fixture.Path}/releases/latest", UriKind.Relative), Ct));
        Assert.True(dto.MigrationsAppliedNotMerged);
    }

    [Fact]
    public async Task FR153_S4_21_GitHub_migrates_the_PR_remote_head_and_pins_the_merge_to_it_not_the_stale_local_branch()
    {
        using var remote = await BareRemote.CreateAsync(Ct);
        const string Pulls = "/repos/acme/widgets/pulls";
        const string Pull = Pulls + "/42";
        const string PrUrl = "https://github.com/acme/widgets/pull/42";
        var branch = new string[1];
        string? mergedAs = null;
        var api = new FakeGitHubApi()
            .On(HttpMethod.Get, Pulls, HttpStatusCode.OK, "[]")
            .On(HttpMethod.Post, Pulls, HttpStatusCode.Created, $$"""{"number":42,"html_url":"{{PrUrl}}"}""")
            .On(HttpMethod.Get, Pull, _ => (HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                number = 42,
                state = mergedAs is null ? "open" : "closed",
                merged = mergedAs is not null,
                merge_commit_sha = mergedAs,
                mergeable = true,
                html_url = PrUrl,
                head = new { sha = ReleaseFlowTests.BareSha(remote, $"refs/heads/{branch[0]}") },
            })))
            .On(HttpMethod.Put, Pull + "/merge", _ => (HttpStatusCode.OK, JsonSerializer.Serialize(new { sha = mergedAs = ReleaseFlowTests.MergeInBare(remote, branch[0]), merged = true })));
        await using var app = remote.App(App(), api, out _);
        using var fixture = await ProjectApi.FixtureAsync(app, git: new { provider = "github_pat", repoUrl = BareRemote.RepoUrl, defaultBranch = "main", token = "ghp_baasPinnedHeadToken0123456789" });
        var id = fixture.Project.Id;
        branch[0] = Tevrin.Domain.Releases.ReleaseVersionRules.BranchName(fixture.Project.Slug, id, Tevrin.Domain.Releases.SemVer.Parse(fixture.Project.DevelopmentVersion!));
        await SeedProductionSupabaseAsync(app, id);
        await ReleaseFlowTests.StartExecutionAsync(app, fixture);
        await AgentJobs.RunQueuedAsync(app, id);

        // Someone pushes a migration to the PR branch on GitHub after AIDE's push: the working copy's local branch is stale.
        var clone = Path.Combine(remote.Root, "push-" + Guid.NewGuid().ToString("N"));
        ReleaseFlowTests.Run(remote.Root, "clone", "-q", "-b", branch[0], remote.BarePath, clone);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(clone, Migration))!);
        await File.WriteAllTextAsync(Path.Combine(clone, Migration), "create table orders (id bigint primary key);\n", Ct);
        ReleaseFlowTests.Run(clone, "add", Migration);
        ReleaseFlowTests.Run(clone, "commit", "-q", "-m", "Add the orders migration on GitHub");
        ReleaseFlowTests.Run(clone, "push", "-q", "origin", branch[0]);
        var remoteHead = ReleaseFlowTests.BareSha(remote, $"refs/heads/{branch[0]}");

        await ReleaseFlowTests.ApproveReleaseGateAsync(app, fixture);
        var jobs = await AgentJobs.RunQueuedAsync(app, id);

        var job = Assert.Single(jobs, j => j.Type == SdlcJobTypes.Release);
        Assert.True(job.Status == JobStatus.Succeeded, job.LastError);
        var run = await ProjectApi.WithDbAsync(app, db => db.DatabaseMigrationRuns.AsNoTracking().Where(r => r.ProjectId == id).OrderBy(r => r.StartedAt).FirstAsync(Ct));
        Assert.Equal((MigrationRunStatus.Succeeded, remoteHead), (run.Status, run.GitSha));
        Assert.Equal(["20261031000000"], run.Applied.Select(a => a.Version));
        Assert.NotEqual(remoteHead, await TestGit.RunAsync(WorkingCopy(id), Ct, "rev-parse", $"refs/heads/{branch[0]}"));
        var merge = api.Requests.Single(r => r.Method == "PUT" && r.Path == Pull + "/merge");
        using var body = JsonDocument.Parse(merge.Body);
        Assert.Equal(remoteHead, body.RootElement.GetProperty("sha").GetString());
    }

    [Fact]
    public async Task FR43_FR153_A_BaaS_release_that_conflicts_fails_with_MERGE_CONFLICT_and_its_files_without_migrating_or_merging()
    {
        var app = App();
        var (fixture, _, _) = await ReleasableWithMigrationAsync(app, "create table orders (id bigint primary key);\n");
        using var _ = fixture;
        var id = fixture.Project.Id;

        // main gets a different file at the same path: the branch now conflicts with it.
        var directory = WorkingCopy(id);
        await TestGit.RunAsync(directory, Ct, "checkout", "-q", "main");
        var file = Path.Combine(directory, Migration.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "create table orders (sku text primary key);\n", Ct);
        await TestGit.RunAsync(directory, Ct, "add", Migration);
        await TestGit.RunAsync(directory, Ct, "commit", "-q", "-m", "A different orders migration on main");
        var mainBefore = await TestGit.RunAsync(directory, Ct, "rev-parse", "main");

        await ReleaseFlowTests.ApproveReleaseGateAsync(app, fixture);
        await AgentJobs.RunQueuedAsync(app, id);

        var release = await ProjectApi.ReadAsync<ReleaseDto>(await fixture.Viewer.Client.GetAsync(new Uri($"{fixture.Path}/releases/latest", UriKind.Relative), Ct));
        Assert.Equal((ReleaseStatus.Failed, ErrorCodes.MergeConflict), (release.Status, release.ErrorCode));
        Assert.Equal([Migration], release.ConflictingFiles);
        Assert.False(await ProjectApi.WithDbAsync(app, db => db.DatabaseMigrationRuns.AnyAsync(r => r.ProjectId == id, Ct)));
        Assert.Equal(mainBefore, await TestGit.RunAsync(directory, Ct, "rev-parse", "main"));
        Assert.Equal(ProjectStatus.Releasing, (await LifecycleSeed.ProjectAsync(app, id)).Status);
    }

    [Theory]
    [InlineData(ManagedDatabaseStatus.Paused)]
    [InlineData(ManagedDatabaseStatus.Error)]
    [InlineData(ManagedDatabaseStatus.Provisioning)]
    public async Task FR153_FR155_A_production_database_that_cant_take_migrations_blocks_the_merge_with_a_failed_run(ManagedDatabaseStatus status)
    {
        var app = App();
        var (fixture, _, mainBefore) = await ReleasableWithMigrationAsync(app, "create table orders (id bigint primary key);\n");
        using var _ = fixture;
        var id = fixture.Project.Id;
        await ProjectApi.WithDbAsync(app, db => db.ManagedDatabases.Where(d => d.ProjectId == id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status), Ct));

        await ReleaseFlowTests.ApproveReleaseGateAsync(app, fixture);
        await AgentJobs.RunQueuedAsync(app, id);

        var release = await ProjectApi.WithDbAsync(app, db => db.Releases.AsNoTracking().SingleAsync(r => r.ProjectId == id, Ct));
        Assert.Equal((ReleaseStatus.Failed, ErrorCodes.MigrationFailed, (string?)null), (release.Status, release.ErrorCode, release.MergeCommitSha));
        Assert.Equal(mainBefore, await TestGit.RunAsync(WorkingCopy(id), Ct, "rev-parse", "main"));
        var run = await ProjectApi.WithDbAsync(app, db => db.DatabaseMigrationRuns.AsNoTracking().SingleAsync(r => r.ProjectId == id, Ct));
        Assert.Equal((MigrationRunStatus.Failed, ErrorCodes.MigrationFailed, (Guid?)run.Id), (run.Status, run.ErrorCode, release.MigrationRunId));
        Assert.Empty(run.Applied);
        var failed = Assert.Single(await LifecycleSeed.EventsAsync(app, id, EventTypes.MigrationRunFailed));
        Assert.Contains(await LifecycleSeed.NotificationJobsAsync(app, id), j => j.Payload.Contains(failed.Id.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR147_S4_21_A_preview_database_with_no_target_set_up_gets_a_migrations_only_rollout()
    {
        var app = App();
        var (fixture, branchHead, _) = await ReleasableWithMigrationAsync(app, "create table orders (id bigint primary key);\n");
        using var _ = fixture;
        var id = fixture.Project.Id;
        await ProjectApi.WithDbAsync(app, db => db.ManagedDatabases.Where(d => d.ProjectId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Environment, DeploymentEnvironment.Preview), Ct));
        var versionId = await DeploymentHarness.VersionIdAsync(app, id);

        Guid rolloutId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var rollouts = scope.ServiceProvider.GetRequiredService<RolloutScheduler>();
            rolloutId = (await rollouts.EnqueuePreviewAsync(id, versionId, "aide/test", branchHead, DeploymentTrigger.Auto, null, DateTimeOffset.UtcNow, Ct))!.Id;
            await scope.ServiceProvider.GetRequiredService<TevrinDbContext>().SaveChangesAsync(Ct);
        }

        await DeploymentHarness.SettleRolloutAsync(app, id, rolloutId);

        var run = await ProjectApi.WithDbAsync(app, db => db.DatabaseMigrationRuns.AsNoTracking().SingleAsync(r => r.ProjectId == id, Ct));
        Assert.Equal((DeploymentEnvironment.Preview, MigrationRunStatus.Succeeded, branchHead), (run.Environment, run.Status, run.GitSha));
        Assert.Single(await LifecycleSeed.EventsAsync(app, id, EventTypes.MigrationRunCompleted));
        var completed = LifecycleSeed.Payload(Assert.Single(await LifecycleSeed.EventsAsync(app, id, EventTypes.PreviewRolloutCompleted)).Payload);
        Assert.Equal("succeeded", completed.GetProperty("state").GetString());
        Assert.Equal(0, completed.GetProperty("components").GetArrayLength());

        // The Review panel is told, and a succeeded migrations-only rollout is recorded as ready, not canceled.
        var dto = await ProjectApi.ReadAsync<ProjectDto>(await fixture.Viewer.Client.GetAsync(new Uri(fixture.Path, UriKind.Relative), Ct));
        Assert.Equal((true, false), (dto.PreviewMigrationsEnabled, dto.DeploymentsEnabled));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var scoped = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            var project = await scoped.Projects.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
            var checkpoint = (await scoped.ReadStateAsync(id, Ct))!.Checkpoint;
            var collected = await scope.ServiceProvider.GetRequiredService<PreviewCollector>().CollectAsync(project, new LifecycleJobPayload(id, checkpoint, "test"), Ct);
            Assert.Equal(DeploymentStatus.Ready, collected!.Check.Status);
        }

        // A manual re-run is accepted, as after restoring a paused database.
        await ProjectApi.ReadAsync<RolloutDto>(await fixture.Contributor.Client.PostAsync(new Uri($"{fixture.Path}/deployments/preview", UriKind.Relative), null, Ct), HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task FR149_A_project_with_no_target_and_no_BaaS_database_gets_no_rollout()
    {
        var app = App();
        using var fixture = await ReleaseFlowTests.ReleasableAsync(app);
        var id = fixture.Project.Id;

        await ReleaseFlowTests.ApproveReleaseGateAsync(app, fixture);
        var jobs = await AgentJobs.RunQueuedAsync(app, id);

        Assert.Equal(JobStatus.Succeeded, Assert.Single(jobs, j => j.Type == SdlcJobTypes.Release).Status);
        Assert.DoesNotContain(jobs, j => j.Type is SdlcJobTypes.ProductionRollout or SdlcJobTypes.PreviewRollout);
    }

    [Fact]
    public async Task FR153_FR155_A_paused_preview_database_fails_the_preview_rollout_with_a_failed_run()
    {
        var app = App();
        var (fixture, branchHead, _) = await ReleasableWithMigrationAsync(app, "create table orders (id bigint primary key);\n");
        using var _ = fixture;
        var id = fixture.Project.Id;
        await ProjectApi.WithDbAsync(app, db => db.ManagedDatabases.Where(d => d.ProjectId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Environment, DeploymentEnvironment.Preview).SetProperty(d => d.Status, ManagedDatabaseStatus.Paused), Ct));
        var job = await ProjectApi.WithDbAsync(app, async db =>
        {
            var now = DateTimeOffset.UtcNow;
            var versionId = await db.ReleaseVersions.AsNoTracking().Where(v => v.ProjectId == id).Select(v => v.Id).SingleAsync(Ct);
            var queued = new Job
            {
                Type = SdlcJobTypes.PreviewRollout,
                ProjectId = id,
                Status = JobStatus.Queued,
                Payload = TevrinJson.Serialize(new RolloutJobPayload(id, DeploymentEnvironment.Preview, versionId, null, "aide/test", branchHead, DeploymentTrigger.Auto, null, now)),
                RunAfter = now,
                CreatedAt = now,
            };
            db.Jobs.Add(queued);
            await db.SaveChangesAsync(Ct);
            return queued;
        });

        await DeploymentHarness.SettleRolloutAsync(app, id, job.Id);

        var run = await ProjectApi.WithDbAsync(app, db => db.DatabaseMigrationRuns.AsNoTracking().SingleAsync(r => r.ProjectId == id, Ct));
        Assert.Equal((DeploymentEnvironment.Preview, MigrationRunStatus.Failed, ErrorCodes.MigrationFailed), (run.Environment, run.Status, run.ErrorCode));
        Assert.Empty(run.Applied);
        Assert.Single(await LifecycleSeed.EventsAsync(app, id, EventTypes.MigrationRunFailed));
        var completed = LifecycleSeed.Payload(Assert.Single(await LifecycleSeed.EventsAsync(app, id, EventTypes.PreviewRolloutCompleted)).Payload);
        Assert.Equal(("failed", ErrorCodes.MigrationFailed), (completed.GetProperty("state").GetString(), completed.GetProperty("errorCode").GetString()));
    }

    [Fact]
    public async Task FR153_S4_21_A_failed_production_migration_blocks_the_merge_with_MIGRATION_FAILED()
    {
        var app = App();
        var (fixture, _, mainBefore) = await ReleasableWithMigrationAsync(app, "-- tevrin-fake:fail\ncreate table orders ();\n");
        using var _ = fixture;
        var id = fixture.Project.Id;

        await ReleaseFlowTests.ApproveReleaseGateAsync(app, fixture);
        await AgentJobs.RunQueuedAsync(app, id);

        var release = await ProjectApi.WithDbAsync(app, db => db.Releases.AsNoTracking().SingleAsync(r => r.ProjectId == id, Ct));
        Assert.Equal((ReleaseStatus.Failed, ErrorCodes.MigrationFailed, (string?)null), (release.Status, release.ErrorCode, release.MergeCommitSha));
        Assert.Contains("nothing was merged", release.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(mainBefore, await TestGit.RunAsync(WorkingCopy(id), Ct, "rev-parse", "main"));
        var run = await ProjectApi.WithDbAsync(app, db => db.DatabaseMigrationRuns.AsNoTracking().SingleAsync(r => r.ProjectId == id, Ct));
        Assert.Equal((MigrationRunStatus.Failed, ErrorCodes.MigrationFailed, (Guid?)run.Id), (run.Status, run.ErrorCode, release.MigrationRunId));
        Assert.Empty(run.Applied);
        Assert.Single(await LifecycleSeed.EventsAsync(app, id, EventTypes.MigrationRunFailed));
        Assert.Equal(ProjectStatus.Releasing, (await LifecycleSeed.ProjectAsync(app, id)).Status);
    }
}
