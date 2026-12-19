using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Connections;
using Tevrin.Api.Features.Databases;
using Tevrin.Api.Features.Deployments;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Release;
using Tevrin.Api.Features.Stack;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Releases;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Infrastructure.Databases;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Llm;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Api.Seed;

public sealed partial class DevSeeder
{
    /// <summary>
    /// DEP-V2 (§9), once per database (its <see cref="EventTypes.DemoProjectReleaseUpgraded"/> marker is written whatever
    /// the outcome): a demo project seeded under 0.1.0 sits in refinement; when it is <b>untouched</b> (<see cref="IsUntouchedAsync"/>)
    /// it is moved to released 0.1.0 exactly as a fresh seed does (<see cref="MarkDemoReleasedAsync"/>: Local repository
    /// tagged <c>v0.1.0</c>, the release version released, a succeeded release, the project released). A demo anyone used
    /// (or one already released by a 0.2.0 seed) is left as it is. Returns the upgraded project, or <c>null</c>.
    /// </summary>
    private static async Task<Guid?> UpgradeV1DemoAsync(IServiceProvider services, TevrinDbContext db, AppUser admin, CancellationToken cancellationToken)
    {
        var projectId = await DemoProjectIdAsync(db, admin, cancellationToken);
        var project = projectId is { } id ? await db.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken) : null;
        var outcome = project is null
            ? UpgradeSkippedMissing
            : await IsUntouchedAsync(db, project, admin, cancellationToken) ? UpgradeReleased : UpgradeSkippedTouched;
        if (outcome == UpgradeReleased)
        {
            await UseFakeLlmAsync(services, db, project!.Id, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await MarkDemoReleasedAsync(services, db, project, cancellationToken);
        }

        db.AddEvent(
            EventTypes.DemoProjectReleaseUpgraded,
            projectId: null,
            new { projectId = project?.Id, outcome, version = outcome == UpgradeReleased ? DemoReleasedVersion : null },
            SystemActor.Name,
            services.GetRequiredService<TimeProvider>().GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return outcome == UpgradeReleased ? project!.Id : null;
    }

    /// <summary>The demo project: the one the <see cref="EventTypes.DemoProjectSeeded"/> marker names, else the seed Admin's project named <see cref="DemoProjectName"/>.</summary>
    private static async Task<Guid?> DemoProjectIdAsync(TevrinDbContext db, AppUser admin, CancellationToken cancellationToken)
    {
        var payload = await db.Events.AsNoTracking()
            .Where(e => e.Type == EventTypes.DemoProjectSeeded)
            .OrderBy(e => e.CreatedAt)
            .Select(e => e.Payload)
            .FirstOrDefaultAsync(cancellationToken);
        if (payload is not null)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("projectId", out var value)
                    && value.ValueKind == System.Text.Json.JsonValueKind.String
                    && value.TryGetGuid(out var id))
                {
                    return id;
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // Not a payload the seed wrote: fall back to the name.
            }
        }

        return await db.ProjectMembers
            .Where(m => m.UserId == admin.Id)
            .Join(db.Projects.Where(p => p.Name == DemoProjectName), m => m.ProjectId, p => p.Id, (m, p) => (Guid?)p.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// DEP-V2: "untouched" is conservative: the demo still looks exactly as the 0.1.0 seed created it.
    /// <list type="bullet">
    /// <item>Named <see cref="DemoProjectName"/>, in refinement / active at the initial checkpoint, never released, with the
    /// seed Admin as its only member (an Owner).</item>
    /// <item>One release version (the current one), in development, untagged, with no base commit.</item>
    /// <item>No artifacts, agent runs, gates, execution steps, review reports, releases, rollbacks or deployments; no jobs
    /// but notifications; no state transition but the creation one; and no project event but <c>PROJECT_CREATED</c> (so no
    /// settings, member, LLM or preset edits).</item>
    /// </list>
    /// Anything else means someone used it, and the upgrade leaves it alone.
    /// </summary>
    private static async Task<bool> IsUntouchedAsync(TevrinDbContext db, Project project, AppUser admin, CancellationToken cancellationToken)
    {
        var id = project.Id;
        var build = await db.ReadStateAsync(id, cancellationToken);
        if (project.Name != DemoProjectName
            || build is null
            || build.Phase != Phase.Refinement
            || build.Status != ProjectStatus.Active
            || build.Checkpoint != LifecycleState.Initial.Version
            || project.ReleasedVersion is not null)
        {
            return false;
        }

        var members = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == id).Select(m => new { m.UserId, m.Role }).ToListAsync(cancellationToken);
        if (members.Count != 1 || members[0].UserId != admin.Id || members[0].Role != ProjectRole.Owner)
        {
            return false;
        }

        var versions = await db.ReleaseVersions.AsNoTracking().Where(v => v.ProjectId == id).ToListAsync(cancellationToken);
        if (versions.Count != 1
            || versions[0].Id != project.CurrentReleaseVersionId
            || versions[0].Status != ReleaseVersionStatus.InDevelopment
            || versions[0].Tag is not null
            || !string.IsNullOrWhiteSpace(versions[0].BaseCommitSha))
        {
            return false;
        }

        return !await db.Artifacts.AnyAsync(a => a.ProjectId == id, cancellationToken)
            && !await db.AgentRuns.AnyAsync(r => r.ProjectId == id, cancellationToken)
            && !await db.ApprovalGates.AnyAsync(g => g.ProjectId == id, cancellationToken)
            && !await db.ExecutionSteps.AnyAsync(s => s.ProjectId == id, cancellationToken)
            && !await db.ComplianceReports.AnyAsync(r => r.ProjectId == id, cancellationToken)
            && !await db.Releases.AnyAsync(r => r.ProjectId == id, cancellationToken)
            && !await db.RollbackEvents.AnyAsync(r => r.ProjectId == id, cancellationToken)
            && !await db.Deployments.AnyAsync(d => d.ProjectId == id, cancellationToken)
            && !await db.Jobs.AnyAsync(j => j.ProjectId == id && j.Type != EngineJobTypes.Notification, cancellationToken)
            && !await db.StateTransitions.AnyAsync(t => t.ProjectId == id && t.FromPhase != null, cancellationToken)
            && !await db.Events.AnyAsync(e => e.ProjectId == id && e.Type != EventTypes.ProjectCreated, cancellationToken);
    }

    /// <summary>
    /// The demo project is seeded once per database: the <see cref="EventTypes.DemoProjectSeeded"/> marker (kept when
    /// the project is deleted) says so. A demo project from before the marker existed (named
    /// <see cref="DemoProjectName"/>, with the seed Admin as a member) counts too, and gets the marker.
    /// </summary>
    private static async Task<bool> DemoAlreadySeededAsync(IServiceProvider services, TevrinDbContext db, AppUser admin, CancellationToken cancellationToken)
    {
        if (await db.Events.AnyAsync(e => e.Type == EventTypes.DemoProjectSeeded, cancellationToken))
        {
            return true;
        }

        var legacy = await db.ProjectMembers
            .Where(m => m.UserId == admin.Id)
            .Join(db.Projects.Where(p => p.Name == DemoProjectName), m => m.ProjectId, p => p.Id, (m, p) => (Guid?)p.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (legacy is null)
        {
            return false;
        }

        AddMarker(services, db, legacy.Value);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static async Task<Guid> CreateDemoProjectAsync(IServiceProvider services, TevrinDbContext db, AppUser admin, bool fakeHosts, CancellationToken cancellationToken)
    {
        var creator = services.GetRequiredService<ProjectCreator>();
        var created = await creator.CreateAsync(
            new CreateProjectRequest
            {
                Name = DemoProjectName,
                Idea = DemoIdea,
                ApprovalMode = ApprovalMode.Advisory,
                Git = new CreateProjectGitRequest { Provider = GitProvider.Local },

                // §9 (0.4.0): the released demo shows a composition.
                Stack = new StackCompositionRequest
                {
                    Frontend = new StackComponentSelection { Pack = "fe-react-vite" },
                    Backend = new StackComponentSelection { Pack = "be-aspnet" },
                    Data = new StackDataSelection { Pack = "data-efcore-postgres" },
                    Vcs = new StackVcsSelection { Pack = "vcs-github" },

                    // §9: Fake hosts, only where the Fake providers run them.
                    Deploy = fakeHosts
                        ? new StackDeploySelection { FrontendHost = "deploy-netlify", BackendHost = "deploy-render", DatabaseHost = "render-postgres" }
                        : null,
                },
            },
            admin.Id,
            SystemActor.Name,
            cancellationToken);
        if (created.IsFailure)
        {
            throw new InvalidOperationException($"The demo project is invalid: {created.Error!.Message}");
        }

        await UseFakeLlmAsync(services, db, created.Value.Id, cancellationToken);
        AddMarker(services, db, created.Value.Id);
        await db.SaveChangesAsync(cancellationToken);
        await MarkDemoReleasedAsync(services, db, created.Value, cancellationToken);
        return created.Value.Id;
    }

    /// <summary>§9: Fake hosts need both Fake providers: deployments (<c>Deployments:Provider=Fake</c>) and databases (<c>Databases:Provider=Fake</c>).</summary>
    private static bool UsesFakeHosts(IServiceProvider services) =>
        services.GetRequiredService<DeploymentAccess>().UsesFake && services.GetRequiredService<IDatabaseProviderResolver>().UsesFake;

    /// <summary>
    /// §9: sets up the Fake hosts of the demos created by this seed run, through the services behind Settings → Deployment
    /// (their jobs finish on the API's workers). Connections are the seed Admin's own, with Fake tokens. A refusal is logged
    /// and leaves a usable demo, whose card offers the setup.
    /// </summary>
    private async Task SeedFakeHostsAsync(IServiceProvider services, Guid adminId, Guid? releasedDemoId, Guid? baasDemoId, CancellationToken cancellationToken)
    {
        if (releasedDemoId is { } released)
        {
            var targets = services.GetRequiredService<DeploymentTargetService>();
            if (await FakeConnectionAsync(services, adminId, PlatformProvider.Netlify, cancellationToken) is { } netlify)
            {
                var (_, failure) = await targets.PutAsync(
                    released, DeploymentComponent.Frontend, new PutDeploymentTargetRequest { Provider = DeploymentProvider.Netlify, ConnectionId = netlify, Create = new CreateDeploymentResourceRequest { Name = "demo-todo-web" } }, adminId, true, SystemActor.Name, cancellationToken);
                LogIfRefused(released, failure?.Error);
            }

            if (await FakeConnectionAsync(services, adminId, PlatformProvider.Render, cancellationToken) is { } render)
            {
                var (_, failure) = await targets.PutAsync(
                    released, DeploymentComponent.Backend, new PutDeploymentTargetRequest { Provider = DeploymentProvider.Render, ConnectionId = render, Create = new CreateDeploymentResourceRequest { Name = "demo-todo-api" } }, adminId, true, SystemActor.Name, cancellationToken);
                LogIfRefused(released, failure?.Error);
                var (_, error) = await services.GetRequiredService<ManagedDatabaseService>().PutAsync(
                    released, DeploymentEnvironment.Production, new PutManagedDatabaseRequest { Provider = ManagedDatabaseProvider.Render, ConnectionId = render, Create = new CreateManagedDatabaseRequest() }, adminId, true, SystemActor.Name, cancellationToken);
                LogIfRefused(released, error);
            }
        }

        if (baasDemoId is { } baas && await FakeConnectionAsync(services, adminId, PlatformProvider.Supabase, cancellationToken) is { } supabase)
        {
            var (_, error) = await services.GetRequiredService<ManagedDatabaseService>().PutAsync(
                baas, DeploymentEnvironment.Production, new PutManagedDatabaseRequest { Provider = ManagedDatabaseProvider.Supabase, ConnectionId = supabase, Create = new CreateManagedDatabaseRequest { Region = "eu-west-2" } }, adminId, true, SystemActor.Name, cancellationToken);
            LogIfRefused(baas, error);
        }

        void LogIfRefused(Guid projectId, DomainError? refused)
        {
            if (refused is not null)
            {
                LogFakeHostRefused(logger, projectId, refused.Code);
            }
        }
    }

    /// <summary>The seed Admin's Fake connection of <paramref name="provider"/> (created through the connection service, which checks it with the Fake).</summary>
    private async Task<Guid?> FakeConnectionAsync(IServiceProvider services, Guid adminId, PlatformProvider provider, CancellationToken cancellationToken)
    {
        var created = await services.GetRequiredService<PlatformConnectionService>().CreateAsync(
            adminId,
            new CreatePlatformConnectionRequest { Provider = provider, Label = "Demo (Fake)", Token = $"fake_seed_{provider.ToWire()}" },
            cancellationToken);
        if (created.IsFailure)
        {
            LogFakeHostRefused(logger, adminId, created.Error!.Code);
            return null;
        }

        return created.Value.Id;
    }

    /// <summary>The demos always run offline on the Fake provider, whatever the system default is.</summary>
    private static async Task UseFakeLlmAsync(IServiceProvider services, TevrinDbContext db, Guid projectId, CancellationToken cancellationToken)
    {
        var llm = await db.ProjectLlmSettings.FirstAsync(s => s.ProjectId == projectId, cancellationToken);
        if (llm.Provider != LlmProvider.Fake)
        {
            var catalog = services.GetRequiredService<ILlmProviderCatalog>();
            llm.Provider = LlmProvider.Fake;
            llm.DefaultModel = catalog.DefaultModel(LlmProvider.Fake);
            llm.ModelsByAgent = new Dictionary<string, Engine.Domain.Agents.LlmChoice>(); // FR-606: every agent on the default
        }
    }

    /// <summary>
    /// DEP-V2: the demo starts released at 0.1.0. Its Local repository is created (initial commit on the default branch)
    /// and tagged <c>v0.1.0</c>; the first release version becomes <c>released</c> with that tag and commit, a succeeded
    /// release attempt is recorded, and the project is put in release / released with one seeded state transition (a seed
    /// shortcut: no agent work is faked). If the repository can't be created (no git CLI), the version is still released
    /// without a commit, so the database stays consistent.
    /// </summary>
    private static async Task MarkDemoReleasedAsync(IServiceProvider services, TevrinDbContext db, Project project, CancellationToken cancellationToken)
    {
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var version = await db.ReleaseVersions.FirstAsync(v => v.Id == project.CurrentReleaseVersionId, cancellationToken);
        var tag = ReleaseRecords.TagFor(version.TagPrefix, DemoReleasedVersion);
        string? commit = null;
        try
        {
            var prepared = await services.GetRequiredService<WorkingCopyPreparer>().PrepareAsync(project.Id, cancellationToken);
            if (prepared.IsSuccess)
            {
                var workingCopies = services.GetRequiredService<IWorkingCopies>();
                var settings = await db.ProjectGitSettings.AsNoTracking().FirstAsync(s => s.ProjectId == project.Id, cancellationToken);
                commit = await workingCopies.ResolveCommitAsync(project.Id, $"refs/heads/{settings.DefaultBranch}", cancellationToken);
                if (commit is not null)
                {
                    await workingCopies.CreateTagAsync(project.Id, tag, commit, ReleaseRules.TagMessage(project.Name, tag, DemoReleasedVersion), cancellationToken);
                }
            }
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
        {
            LogDemoRepositoryFailed(services.GetRequiredService<ILogger<DevSeeder>>(), ex, project.Id);
            commit = null;
        }

        await db.Entry(version).ReloadAsync(cancellationToken);
        version.Version = DemoReleasedVersion;
        version.Status = ReleaseVersionStatus.Released;
        version.Tag = tag;
        version.MergeCommitSha = commit;
        version.ReleasedAt = now;

        var tracked = await db.Projects.FirstAsync(p => p.Id == project.Id, cancellationToken);
        var checkpoint = (await db.StateAsync(tracked, cancellationToken)).Checkpoint;
        await SeedMoveAsync(services, db, tracked, Phase.Release, ProjectStatus.Released, checkpoint, now, cancellationToken);
        tracked.ReleasedVersion = DemoReleasedVersion;
        tracked.DevelopmentVersion = null;
        tracked.UpdatedAt = now;
        db.StateTransitions.Add(new StateTransition
        {
            ProjectId = project.Id,
            ReleaseVersionId = version.Id,
            FromPhase = Phase.Refinement,
            ToPhase = Phase.Release,
            Actor = SystemActor.Name,
            Reason = DemoReleasedReason,
            Checkpoint = checkpoint,
            Kind = PipelineTransitionKinds.Advance, // a seeded forward shortcut
            CreatedAt = now,
        });
        db.Releases.Add(new Release
        {
            ProjectId = project.Id,
            ReleaseVersionId = version.Id,
            Checkpoint = checkpoint,
            Tag = tag,
            MergeCommitSha = commit,
            Status = ReleaseStatus.Succeeded,
            Attempt = 1,
            CreatedAt = now,
            CompletedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
