using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Api.Seed;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Seed;

/// <summary>DEP-2: the dev seed (Admin + demo project) is idempotent, runs only on a fully migrated database, and
/// only when <c>Seed:Enabled</c>. Each test uses its own database on the shared server.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class DevSeederTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DEP2_Seeding_twice_creates_one_admin_and_one_demo_project()
    {
        await using var app = await AppAsync();

        await Task.WhenAll(SeedAsync(app), SeedAsync(app));
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var admin = await db.Users.SingleAsync(u => u.Email == DevSeeder.AdminEmail, Ct);
            Assert.Equal((SystemRole.Admin, DevSeeder.AdminName), (admin.SystemRole, admin.Name));
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Name == DevSeeder.DemoProjectName, Ct)).Id);
            Assert.Equal((DevSeeder.DemoProjectName, Phase.Release, ProjectStatus.Released, ApprovalMode.Advisory), (project.Name, project.CurrentPhase, project.Status, project.ApprovalMode));
            var owner = await db.ProjectMembers.SingleAsync(m => m.ProjectId == project.Id, Ct);
            Assert.Equal((admin.Id, ProjectRole.Owner), (owner.UserId, owner.Role));
            Assert.Equal(LlmProvider.Fake, (await db.ProjectLlmSettings.SingleAsync(s => s.ProjectId == project.Id, Ct)).Provider);
            Assert.Equal(GitProvider.Local, (await db.ProjectGitSettings.SingleAsync(s => s.ProjectId == project.Id, Ct)).Provider);
            var marker = await db.Events.SingleAsync(e => e.Type == EventTypes.DemoProjectSeeded, Ct);
            Assert.Null(marker.ProjectId);
            Assert.Contains(project.Id.ToString(), marker.Payload, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task DEPV2_Demo_project_is_released_at_0_1_0_with_a_tagged_local_repository()
    {
        await using var app = await AppAsync();
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Name == DevSeeder.DemoProjectName, Ct)).Id);
            Assert.Equal(("0.1.0", (string?)null), (project.ReleasedVersion, project.DevelopmentVersion));
            var version = await db.ReleaseVersions.SingleAsync(v => v.ProjectId == project.Id, Ct);
            Assert.Equal((ReleaseVersionStatus.Released, "0.1.0", "v0.1.0"), (version.Status, version.Version, version.Tag));
            Assert.Equal(version.Id, project.CurrentReleaseVersionId);
            Assert.NotNull(version.MergeCommitSha);
            var release = await db.Releases.SingleAsync(r => r.ProjectId == project.Id, Ct);
            Assert.Equal((ReleaseStatus.Succeeded, "v0.1.0", version.Id), (release.Status, release.Tag, release.ReleaseVersionId));

            // §9 (0.4.0): the released demo shows a composition.
            Assert.Equal("be-aspnet", Domain.Stack.StackCompositionJson.Deserialize(version.StackComposition)!.Backend!.Pack);
            Assert.Equal(["fe-react-vite", "be-aspnet", "data-efcore-postgres", "vcs-github"], project.StackPacks.Take(4));

            // The tag exists in the Local repository, so starting 0.1.0 again would be TAG_EXISTS and 0.2.0 is possible.
            var git = app.Services.GetRequiredService<IWorkingCopies>();
            var tag = await git.TagAsync(project.Id, "v0.1.0", Ct);
            Assert.Equal(version.MergeCommitSha, tag?.Commit);
        });
    }

    [Fact]
    public async Task DEPV2_An_untouched_0_1_0_demo_in_refinement_is_upgraded_once_to_released_0_1_0()
    {
        await using var app = await AppAsync();
        var projectId = await SeedV1DemoAsync(app);

        await SeedAsync(app);
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId, Ct)).Id);
            Assert.Equal((Phase.Release, ProjectStatus.Released, "0.1.0", (string?)null), (project.CurrentPhase, project.Status, project.ReleasedVersion, project.DevelopmentVersion));
            var version = await db.ReleaseVersions.SingleAsync(v => v.ProjectId == projectId, Ct);
            Assert.Equal((ReleaseVersionStatus.Released, "0.1.0", "v0.1.0"), (version.Status, version.Version, version.Tag));
            Assert.NotNull(version.MergeCommitSha);
            var release = await db.Releases.SingleAsync(r => r.ProjectId == projectId, Ct);
            Assert.Equal((ReleaseStatus.Succeeded, "v0.1.0"), (release.Status, release.Tag));
            Assert.Single(await db.StateTransitions.Where(t => t.ProjectId == projectId && t.Reason == DevSeeder.DemoReleasedReason).ToListAsync(Ct));
            var marker = await db.Events.SingleAsync(e => e.Type == EventTypes.DemoProjectReleaseUpgraded, Ct);
            Assert.Null(marker.ProjectId);
            Assert.Equal(DevSeeder.UpgradeReleased, Outcome(marker.Payload));
            Assert.Equal(1, await db.Projects.CountAsync(p => p.Name == DevSeeder.DemoProjectName, Ct));

            var tag = await app.Services.GetRequiredService<IWorkingCopies>().TagAsync(projectId, "v0.1.0", Ct);
            Assert.Equal(version.MergeCommitSha, tag?.Commit);
        });
    }

    [Fact]
    public async Task DEPV2_A_0_1_0_demo_someone_used_is_left_in_refinement_and_the_upgrade_does_not_run_again()
    {
        await using var app = await AppAsync();
        var projectId = await SeedV1DemoAsync(app);
        await WithDbAsync(app, async db =>
        {
            db.AddEvent(EventTypes.ProjectUpdated, projectId, new { field = "approvalMode" }, "someone", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(Ct);
        });

        await SeedAsync(app);
        await WithDbAsync(app, db => db.Events.Where(e => e.ProjectId == projectId && e.Type == EventTypes.ProjectUpdated).ExecuteDeleteAsync(Ct));
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId, Ct)).Id);
            Assert.Equal((Phase.Refinement, ProjectStatus.Active, (string?)null), (project.CurrentPhase, project.Status, project.ReleasedVersion));
            Assert.Equal(ReleaseVersionStatus.InDevelopment, (await db.ReleaseVersions.SingleAsync(v => v.ProjectId == projectId, Ct)).Status);
            Assert.False(await db.Releases.AnyAsync(r => r.ProjectId == projectId, Ct));
            var marker = await db.Events.SingleAsync(e => e.Type == EventTypes.DemoProjectReleaseUpgraded, Ct);
            Assert.Equal(DevSeeder.UpgradeSkippedTouched, Outcome(marker.Payload));
        });
    }

    [Fact]
    public async Task DEPV2_A_fresh_seed_is_not_upgraded_twice()
    {
        await using var app = await AppAsync();
        await SeedAsync(app);
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Name == DevSeeder.DemoProjectName, Ct)).Id);
            Assert.Single(await db.Releases.Where(r => r.ProjectId == project.Id).ToListAsync(Ct));
            Assert.Single(await db.StateTransitions.Where(t => t.ProjectId == project.Id && t.Reason == DevSeeder.DemoReleasedReason).ToListAsync(Ct));
            var marker = await db.Events.SingleAsync(e => e.Type == EventTypes.DemoProjectReleaseUpgraded, Ct);
            Assert.Equal(DevSeeder.UpgradeSkippedTouched, Outcome(marker.Payload));
        });
    }

    private static string? Outcome(string payload)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(payload);
        return doc.RootElement.GetProperty("outcome").GetString();
    }

    /// <summary>A database as the 0.1.0 seed left it: the seed Admin and the demo project in refinement, with its marker.</summary>
    private static async Task<Guid> SeedV1DemoAsync(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var admin = new AppUser { Email = DevSeeder.AdminEmail, UserName = DevSeeder.AdminEmail, Name = DevSeeder.AdminName, SystemRole = SystemRole.Admin, EmailConfirmed = true, CreatedAt = DateTimeOffset.UtcNow };
        Assert.True((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(admin, TevrinApiFactory.Password)).Succeeded);
        var created = await services.GetRequiredService<Api.Features.Projects.ProjectCreator>().CreateAsync(
            new Api.Features.Projects.CreateProjectRequest
            {
                Name = DevSeeder.DemoProjectName,
                Idea = DevSeeder.DemoIdea,
                ApprovalMode = ApprovalMode.Advisory,
                Git = new Api.Features.Projects.CreateProjectGitRequest { Provider = GitProvider.Local },
            },
            admin.Id,
            SystemActor.Name,
            Ct);
        Assert.True(created.IsSuccess);
        var db = services.GetRequiredService<TevrinDbContext>();
        db.AddEvent(EventTypes.DemoProjectSeeded, projectId: null, new { projectId = created.Value.Id }, SystemActor.Name, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(Phase.Refinement, (await BuildStateSeed.ViewAsync(db, created.Value.Id)).CurrentPhase);
        return created.Value.Id;
    }

    [Fact]
    public async Task S9_FR129_The_second_demo_is_seeded_migrated_from_nextjs_frontend_in_planning_once_and_the_Fake_plans_it()
    {
        await using var app = await AppAsync();
        await SeedAsync(app);
        await SeedAsync(app);

        var projectId = Guid.Empty;
        await WithDbAsync(app, async db =>
        {
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Name == DevSeeder.DemoPresetProjectName, Ct)).Id);
            projectId = project.Id;
            Assert.Equal((Phase.Planning, 3), (project.CurrentPhase, project.Checkpoint));
            var version = await db.ReleaseVersions.SingleAsync(v => v.ProjectId == project.Id, Ct);
            Assert.Equal((DevSeeder.DemoPresetId, DevSeeder.DemoPresetVersion, ReleaseVersionStatus.InDevelopment), (version.PresetId, version.PresetVersion, version.Status));
            var composition = Domain.Stack.StackCompositionJson.Deserialize(version.StackComposition)!;
            Assert.Equal(("fe-nextjs", ".", (Domain.Stack.StackComponent?)null, (Domain.Stack.StackDataLayer?)null), (composition.Frontend!.Pack, composition.Frontend.Path, composition.Backend, composition.Data));
            Assert.Equal(LlmProvider.Fake, (await db.ProjectLlmSettings.SingleAsync(s => s.ProjectId == project.Id, Ct)).Provider);
            var artifacts = await db.Artifacts.Where(a => a.ProjectId == project.Id).OrderBy(a => a.Type).ToListAsync(Ct);
            Assert.All(artifacts, a => Assert.Equal(Tevrin.Engine.Domain.Artifacts.ArtifactStatus.Locked, a.Status));
            Assert.Contains("## Routes & Rendering Strategy", artifacts.Single(a => a.Type == SdlcArtifacts.TechnicalSpecification).Content, StringComparison.Ordinal);
            Assert.Single(await db.Events.Where(e => e.Type == EventTypes.DemoPresetProjectSeeded).ToListAsync(Ct));
            Assert.Equal(4, await db.Projects.CountAsync(Ct));
        });

        var jobs = await Support.AgentJobs.RunQueuedAsync(app, projectId);

        Assert.Equal((SdlcJobTypes.PlanGeneration, Tevrin.Engine.Domain.Jobs.JobStatus.Succeeded), (Assert.Single(jobs).Type, jobs[0].Status));
        await WithDbAsync(app, async db =>
        {
            var plan = await db.Artifacts.SingleAsync(a => a.ProjectId == projectId && a.Type == SdlcArtifacts.ImplementationPlan, Ct);
            Assert.Contains("**Agent:** scaffolder", plan.Content, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task S9_A_third_demo_on_fe_vue_and_Supabase_BaaS_is_seeded_in_specification_once_and_the_Fake_writes_its_spec()
    {
        await using var app = await AppAsync();
        await SeedAsync(app);
        await SeedAsync(app);

        var projectId = Guid.Empty;
        await WithDbAsync(app, async db =>
        {
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Name == DevSeeder.DemoBaasProjectName, Ct)).Id);
            projectId = project.Id;
            Assert.Equal((Phase.Specification, 2), (project.CurrentPhase, project.Checkpoint));
            Assert.Contains("fe-vue", project.StackPacks);
            Assert.Contains("data-supabase", project.StackPacks);
            var version = await db.ReleaseVersions.SingleAsync(v => v.ProjectId == project.Id, Ct);
            Assert.Equal("baas", Domain.Stack.StackCompositionJson.Deserialize(version.StackComposition)!.Data!.Mode);
            Assert.Null(version.PresetId);
            Assert.Equal(Tevrin.Engine.Domain.Artifacts.ArtifactStatus.Locked, (await db.Artifacts.SingleAsync(a => a.ProjectId == project.Id, Ct)).Status);
            Assert.Single(await db.Events.Where(e => e.Type == EventTypes.DemoStackProjectSeeded).ToListAsync(Ct));
        });

        var jobs = await Support.AgentJobs.RunQueuedAsync(app, projectId);

        Assert.Equal((SdlcJobTypes.SpecGeneration, Tevrin.Engine.Domain.Jobs.JobStatus.Succeeded), (Assert.Single(jobs).Type, jobs[0].Status));
    }

    [Fact]
    public async Task S9_FR179_FR193_A_fourth_demo_is_seeded_once_in_analysis_with_one_unknown_layer_and_a_Fake_tracker_import()
    {
        await using var app = await AppAsync();
        await SeedAsync(app);
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Name == DevSeeder.DemoAnalysisProjectName, Ct)).Id);
            Assert.Equal((Phase.Analysis, ProjectStatus.Active, 1), (project.CurrentPhase, project.Status, project.Checkpoint));
            Assert.Equal(LlmProvider.Fake, (await db.ProjectLlmSettings.SingleAsync(s => s.ProjectId == project.Id, Ct)).Provider);
            var version = await db.ReleaseVersions.SingleAsync(v => v.ProjectId == project.Id, Ct);
            Assert.Equal(StackSource.Infer, version.StackSource);
            Assert.Null(version.StackComposition);
            Assert.False(string.IsNullOrWhiteSpace(version.BaseCommitSha));

            // FR-178: the base commit holds the Vite + React skeleton the profile describes.
            var files = await app.Services.GetRequiredService<IWorkingCopies>().ListPathsAtCommitAsync(project.Id, version.BaseCommitSha!, 100, Ct);
            Assert.NotNull(files);
            Assert.Subset(files.ToHashSet(), new HashSet<string> { "package.json", "index.html", "src/main.tsx" });

            // Rule 8: only the creation transition, straight into analysis (no refinement → analysis).
            var transition = await db.StateTransitions.SingleAsync(t => t.ProjectId == project.Id, Ct);
            Assert.Equal(((Phase?)null, Phase.Analysis), (transition.FromPhase, transition.ToPhase));

            var profile = await db.Artifacts.SingleAsync(a => a.ProjectId == project.Id && a.Type == SdlcArtifacts.StackProfile, Ct);
            Assert.Equal((1, Tevrin.Engine.Domain.Artifacts.ArtifactStatus.Draft), (profile.Version, profile.Status));
            var parsed = Domain.Stack.StackProfile.Parse(profile.Content);
            Assert.True(parsed.IsSuccess);
            Assert.Equal(["backend"], Domain.Stack.StackProfile.Unresolved(parsed.Value.Document));

            var import = await db.TrackerImports.SingleAsync(i => i.ProjectId == project.Id, Ct);
            Assert.Equal((Domain.Trackers.TrackerProvider.Jira, Domain.Trackers.TrackerImportStatus.Completed, DevSeeder.DemoImportKeys.Count), (import.Provider, import.Status, import.ItemCount));
            var snapshot = await db.Artifacts.SingleAsync(a => a.ProjectId == project.Id && a.Type == SdlcArtifacts.SourceItems, Ct);
            Assert.Equal((import.SourceArtifactId, 1, Tevrin.Engine.Domain.Artifacts.ArtifactStatus.Locked), ((Guid?)snapshot.Id, snapshot.Version, snapshot.Status));
            Assert.Contains("FAKE-1", snapshot.Content, StringComparison.Ordinal);

            // Seeded quietly: no agent job and no notification.
            Assert.False(await db.Jobs.AnyAsync(j => j.ProjectId == project.Id && j.Type != EngineJobTypes.Notification, Ct));
            Assert.False(await db.Notifications.AnyAsync(n => n.ProjectId == project.Id, Ct));
            Assert.Single(await db.Events.Where(e => e.Type == EventTypes.DemoAnalysisProjectSeeded).ToListAsync(Ct));
        });
    }

    [Fact]
    public async Task DEP2_Existing_admin_account_is_untouched()
    {
        await using var app = await AppAsync();
        string hash;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var mine = new AppUser { Email = DevSeeder.AdminEmail, UserName = DevSeeder.AdminEmail, Name = "Mine", SystemRole = SystemRole.User, CreatedAt = DateTimeOffset.UtcNow };
            Assert.True((await users.CreateAsync(mine, TevrinApiFactory.Password)).Succeeded);
            hash = mine.PasswordHash!;
        }

        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var user = await db.Users.SingleAsync(Ct);
            Assert.Equal(("Mine", SystemRole.User, hash), (user.Name, user.SystemRole, user.PasswordHash));
            var project = await BuildStateSeed.ViewAsync(db, (await db.Projects.AsNoTracking().SingleAsync(p => p.Name == DevSeeder.DemoProjectName, Ct)).Id);
            Assert.True(await db.ProjectMembers.AnyAsync(m => m.ProjectId == project.Id && m.UserId == user.Id && m.Role == ProjectRole.Owner, Ct));
        });
    }

    [Fact]
    public async Task DEP2_Pending_migrations_skip_the_seed()
    {
        var connectionString = await factory.CreateEmptyDatabaseAsync(Ct);
        await using var app = App(connectionString);

        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            Assert.Empty(await db.Database.GetAppliedMigrationsAsync(Ct));
            Assert.NotEmpty(await db.Database.GetPendingMigrationsAsync(Ct));
        });
        Assert.Contains(factory.Logs.Entries, e => e.Category == typeof(DevSeeder).FullName && e.Message.Contains("pending migration", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DEP2_Deleted_demo_project_is_not_recreated()
    {
        await using var app = await AppAsync();
        await SeedAsync(app);

        await WithDbAsync(app, async db => Assert.Equal(4, await db.Projects.ExecuteDeleteAsync(Ct)));
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            Assert.False(await db.Projects.AnyAsync(Ct));
            Assert.Equal(1, await db.Events.CountAsync(e => e.Type == EventTypes.DemoProjectSeeded, Ct));
            Assert.Equal(1, await db.Events.CountAsync(e => e.Type == EventTypes.DemoPresetProjectSeeded, Ct));
            Assert.Equal(1, await db.Events.CountAsync(e => e.Type == EventTypes.DemoStackProjectSeeded, Ct));
            Assert.Equal(1, await db.Events.CountAsync(e => e.Type == EventTypes.DemoAnalysisProjectSeeded, Ct));
        });
    }

    [Fact]
    public async Task DEP2_Demo_project_seeded_before_the_marker_is_not_duplicated()
    {
        await using var app = await AppAsync();
        await SeedAsync(app);
        await WithDbAsync(app, db => db.Events.Where(e => e.Type == EventTypes.DemoProjectSeeded).ExecuteDeleteAsync(Ct));

        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            Assert.Equal(1, await db.Projects.CountAsync(p => p.Name == DevSeeder.DemoProjectName, Ct));
            Assert.Equal(1, await db.Events.CountAsync(e => e.Type == EventTypes.DemoProjectSeeded, Ct));
        });
    }

    [Fact]
    public async Task DEP2_Seeding_is_off_by_default()
    {
        await using var app = await AppAsync();

        Assert.False(app.Services.GetRequiredService<IOptions<SeedOptions>>().Value.Enabled);
        await WithDbAsync(app, async db =>
        {
            Assert.False(await db.Users.AnyAsync(Ct));
            Assert.False(await db.Projects.AnyAsync(Ct));
        });
    }

    [Fact]
    public async Task DEP2_Seed_runs_at_startup_when_enabled()
    {
        var connectionString = await factory.CreateMigratedDatabaseAsync(Ct);
        await using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
            b.UseSetting("Seed:Enabled", "true");
        });

        _ = app.Services; // starts the host and its hosted services

        await WithDbAsync(app, async db =>
        {
            Assert.True(await db.Users.AnyAsync(u => u.Email == DevSeeder.AdminEmail, Ct));
            Assert.Equal([DevSeeder.DemoPresetProjectName, DevSeeder.DemoProjectName, DevSeeder.DemoBaasProjectName, DevSeeder.DemoAnalysisProjectName], await db.Projects.OrderBy(p => p.Name).Select(p => p.Name).ToListAsync(Ct));
        });
    }

    [Fact]
    public async Task S9_Under_the_Fake_providers_the_released_demo_has_Fake_hosts_and_the_BaaS_demo_a_Fake_Supabase_database()
    {
        var connectionString = await factory.CreateMigratedDatabaseAsync(Ct);
        await using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
            b.UseSetting("Deployments:Provider", "Fake");
            b.UseSetting("Deployments:AllowFake", "true");
            b.UseSetting("Databases:Provider", "Fake");
        });
        await SeedAsync(app);
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            var released = await db.Projects.SingleAsync(p => p.Name == DevSeeder.DemoProjectName, Ct);
            var version = await db.ReleaseVersions.SingleAsync(v => v.ProjectId == released.Id, Ct);
            var deploy = Domain.Stack.StackCompositionJson.Deserialize(version.StackComposition)!.Deploy;
            Assert.Equal(("deploy-netlify", "deploy-render", "render-postgres"), (deploy.FrontendHost, deploy.BackendHost, deploy.DatabaseHost));
            var targets = await db.DeploymentTargets.Where(t => t.ProjectId == released.Id).OrderBy(t => t.Component).Select(t => t.Provider).ToListAsync(Ct);
            Assert.Equal(2, targets.Count);
            Assert.Contains(DeploymentProvider.Netlify, targets);
            Assert.Contains(DeploymentProvider.Render, targets);
            Assert.Equal(ManagedDatabaseProvider.Render, (await db.ManagedDatabases.SingleAsync(d => d.ProjectId == released.Id, Ct)).Provider);

            var baas = await db.Projects.SingleAsync(p => p.Name == DevSeeder.DemoBaasProjectName, Ct);
            var database = await db.ManagedDatabases.SingleAsync(d => d.ProjectId == baas.Id, Ct);
            Assert.Equal((ManagedDatabaseProvider.Supabase, DeploymentEnvironment.Production), (database.Provider, database.Environment));

            // Seeded once: a second run adds no connection.
            Assert.Equal(3, await db.PlatformConnections.CountAsync(Ct));
        });
    }

    [Fact]
    public async Task S9_With_real_providers_the_demos_stay_without_hosts_and_connections()
    {
        var connectionString = await factory.CreateMigratedDatabaseAsync(Ct);
        await using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString);
            b.UseSetting("Deployments:Provider", "Vercel");
            b.UseSetting("Databases:Provider", "Platform");
        });
        await SeedAsync(app);

        await WithDbAsync(app, async db =>
        {
            Assert.False(await db.DeploymentTargets.AnyAsync(Ct));
            Assert.False(await db.ManagedDatabases.AnyAsync(Ct));
            Assert.False(await db.PlatformConnections.AnyAsync(Ct));
        });
    }

    private async Task<WebApplicationFactory<Program>> AppAsync() => App(await factory.CreateMigratedDatabaseAsync(Ct));

    private WebApplicationFactory<Program> App(string connectionString) =>
        factory.WithWebHostBuilder(b => b.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connectionString));

    private static async Task SeedAsync(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var seeder = new DevSeeder(
            scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>(),
            scope.ServiceProvider.GetRequiredService<ILogger<DevSeeder>>());
        await seeder.SeedAsync(scope.ServiceProvider, Ct);
    }

    private static async Task WithDbAsync(WebApplicationFactory<Program> app, Func<TevrinDbContext, Task> action)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<TevrinDbContext>());
    }
}
