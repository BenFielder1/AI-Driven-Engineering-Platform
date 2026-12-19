using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Features.Trackers;
using Tevrin.Api.Jobs;
using Tevrin.Domain.Access;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Domain.Trackers;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Infrastructure.Stack;
using Tevrin.Infrastructure.Trackers;

namespace Tevrin.Api.Seed;

public sealed partial class DevSeeder
{
    /// <summary>
    /// §9, FR-129: the preset demo, created once as the RetirePresets migration converts a <see cref="DemoPresetId"/>
    /// project: the equivalent composition (<c>fe-nextjs</c> at <c>.</c>, no backend or data, <c>vcs-github</c>, no hosts) and
    /// the retired preset id and version kept as history. The project request (checkpoint 1) and the specification
    /// (checkpoint 2, the eleven sections plus the composition's) are locked, the project is put in planning at checkpoint 3
    /// with one seeded transition, and the plan generation job is queued in the same transaction (a seed shortcut, like the
    /// released demo). The marker is written even when the stack catalog didn't load (no retry on every start).
    /// </summary>
    private static async Task<Guid?> CreatePresetDemoProjectAsync(IServiceProvider services, TevrinDbContext db, AppUser admin, CancellationToken cancellationToken)
    {
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        if (services.GetRequiredService<IStackCatalog>().Catalog is null)
        {
            db.AddEvent(EventTypes.DemoPresetProjectSeeded, projectId: null, new { projectId = (Guid?)null, presetId = DemoPresetId, skipped = "stack catalog not loaded" }, SystemActor.Name, now);
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }

        var created = await services.GetRequiredService<ProjectCreator>().CreateAsync(
            new CreateProjectRequest
            {
                Name = DemoPresetProjectName,
                Idea = DemoPresetIdea,
                ApprovalMode = ApprovalMode.Advisory,
                Git = new CreateProjectGitRequest { Provider = GitProvider.Local },
                Stack = new StackCompositionRequest
                {
                    Frontend = new StackComponentSelection { Pack = "fe-nextjs", Path = "." },
                    Backend = new StackComponentSelection { Pack = StackIds.None },
                    Data = new StackDataSelection { Pack = StackIds.None },
                    Vcs = new StackVcsSelection { Pack = "vcs-github" },
                    Deploy = new StackDeploySelection { FrontendHost = StackIds.None, Local = StackIds.None },
                },
            },
            admin.Id,
            SystemActor.Name,
            cancellationToken);
        if (created.IsFailure)
        {
            throw new InvalidOperationException($"The preset demo project is invalid: {created.Error!.Message}");
        }

        var projectId = created.Value.Id;
        await UseFakeLlmAsync(services, db, projectId, cancellationToken);
        var project = await db.Projects.FirstAsync(p => p.Id == projectId, cancellationToken);
        var versionId = project.CurrentReleaseVersionId!.Value;
        var version = await db.ReleaseVersions.FirstAsync(v => v.Id == versionId, cancellationToken);

        // FR-129: the retired preset stays on the version as history ("Preset nextjs-frontend@1.0.0 (retired, migrated)").
        version.PresetId = DemoPresetId;
        version.PresetVersion = DemoPresetVersion;
        const int planningCheckpoint = 3;
        AddLockedArtifact(db, project, versionId, SdlcArtifacts.ProjectRequest, 1, PresetDemoRequest(), admin.Id, now);
        AddLockedArtifact(db, project, versionId, SdlcArtifacts.TechnicalSpecification, 2, PresetDemoSpecification(await SpecSectionsAsync(services, version, cancellationToken)), admin.Id, now);
        await EnterPhaseAsync(services, db, project, versionId, Phase.Planning, planningCheckpoint, DemoPresetReason, now, cancellationToken);
        await services.GetRequiredService<JobEnqueuer>().EnqueueAsync(
            SdlcJobTypes.PlanGeneration,
            new LifecycleJobPayload(projectId, planningCheckpoint, LifecycleJobPayload.StageEntered),
            projectId,
            cancellationToken,
            now);
        db.AddEvent(EventTypes.DemoPresetProjectSeeded, projectId: null, new { projectId, presetId = DemoPresetId }, SystemActor.Name, now);
        await db.SaveChangesAsync(cancellationToken);
        return projectId;
    }

    /// <summary>
    /// §9 (0.4.0): the BaaS demo, created once: <c>fe-vue</c> + <c>data-supabase</c> (BaaS) on Local Git, the project request
    /// locked (checkpoint 1), the project put in specification at checkpoint 2 with one seeded transition and the spec
    /// generation job queued (a seed shortcut). The marker is written even when the catalog didn't load.
    /// </summary>
    private static async Task<Guid?> CreateBaasDemoProjectAsync(IServiceProvider services, TevrinDbContext db, AppUser admin, CancellationToken cancellationToken)
    {
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        if (services.GetRequiredService<IStackCatalog>().Catalog is null)
        {
            db.AddEvent(EventTypes.DemoStackProjectSeeded, projectId: null, new { projectId = (Guid?)null, skipped = "stack catalog not loaded" }, SystemActor.Name, now);
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }

        var created = await services.GetRequiredService<ProjectCreator>().CreateAsync(
            new CreateProjectRequest
            {
                Name = DemoBaasProjectName,
                Idea = DemoBaasIdea,
                ApprovalMode = ApprovalMode.Advisory,
                Git = new CreateProjectGitRequest { Provider = GitProvider.Local },
                Stack = new StackCompositionRequest
                {
                    Frontend = new StackComponentSelection { Pack = "fe-vue" },
                    Backend = new StackComponentSelection { Pack = StackIds.None },
                    Data = new StackDataSelection { Pack = "data-supabase", Mode = "baas" },
                    Vcs = new StackVcsSelection { Pack = "vcs-github" },
                },
            },
            admin.Id,
            SystemActor.Name,
            cancellationToken);
        if (created.IsFailure)
        {
            throw new InvalidOperationException($"The BaaS demo project is invalid: {created.Error!.Message}");
        }

        var projectId = created.Value.Id;
        await UseFakeLlmAsync(services, db, projectId, cancellationToken);
        var project = await db.Projects.FirstAsync(p => p.Id == projectId, cancellationToken);
        var versionId = project.CurrentReleaseVersionId!.Value;
        const int specificationCheckpoint = 2;
        AddLockedArtifact(db, project, versionId, SdlcArtifacts.ProjectRequest, 1, BaasDemoRequest(), admin.Id, now);
        await EnterPhaseAsync(services, db, project, versionId, Phase.Specification, specificationCheckpoint, DemoBaasReason, now, cancellationToken);
        await services.GetRequiredService<JobEnqueuer>().EnqueueAsync(
            SdlcJobTypes.SpecGeneration,
            new LifecycleJobPayload(projectId, specificationCheckpoint, LifecycleJobPayload.StageEntered),
            projectId,
            cancellationToken,
            now);
        db.AddEvent(EventTypes.DemoStackProjectSeeded, projectId: null, new { projectId, packs = project.StackPacks }, SystemActor.Name, now);
        await db.SaveChangesAsync(cancellationToken);
        return projectId;
    }

    /// <summary>
    /// §9 (0.5.0): the stack inference demo, created once on Local Git with the Fake LLM: its version infers its stack
    /// (<c>stack_source = infer</c>) from a small Vite + React skeleton committed to the Local repository, and is in <b>analysis</b>
    /// at checkpoint 1 with only its creation transition (into analysis), as a project created with "Infer" is. A
    /// <c>stack_profile</c> v1 draft holds one <c>unknown</c> layer (the backend, with the agent's question), so the Analysis page shows "Needs your input" and Approve is refused until it is answered. A completed Fake
    /// Jira import of <see cref="DemoImportKeys"/> (read from the Fake tracker in-process, whatever <c>Trackers:Provider</c> is) has
    /// written the locked <c>source_items</c> v1. No agent job is queued and no event but the marker is written, so nothing
    /// notifies. The marker is written even when the catalog didn't load.
    /// </summary>
    private static async Task<Guid?> CreateAnalysisDemoProjectAsync(IServiceProvider services, TevrinDbContext db, AppUser admin, CancellationToken cancellationToken)
    {
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        if (services.GetRequiredService<IStackCatalog>().Catalog is null)
        {
            db.AddEvent(EventTypes.DemoAnalysisProjectSeeded, projectId: null, new { projectId = (Guid?)null, skipped = "stack catalog not loaded" }, SystemActor.Name, now);
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }

        var created = await services.GetRequiredService<ProjectCreator>().CreateAsync(
            new CreateProjectRequest
            {
                Name = DemoAnalysisProjectName,
                Idea = DemoAnalysisIdea,
                ApprovalMode = ApprovalMode.Advisory,
                Git = new CreateProjectGitRequest { Provider = GitProvider.Local },
            },
            admin.Id,
            SystemActor.Name,
            cancellationToken);
        if (created.IsFailure)
        {
            throw new InvalidOperationException($"The analysis demo project is invalid: {created.Error!.Message}");
        }

        var projectId = created.Value.Id;
        await UseFakeLlmAsync(services, db, projectId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var baseCommit = await SkeletonCommitAsync(services, projectId, cancellationToken);

        var project = await db.Projects.FirstAsync(p => p.Id == projectId, cancellationToken);
        var versionId = project.CurrentReleaseVersionId!.Value;
        var version = await db.ReleaseVersions.FirstAsync(v => v.Id == versionId, cancellationToken);

        // Preparing the working copy records the version's branch with a direct UPDATE, which moves its xmin: reload the
        // tracked version (from ProjectCreator) before changing it, or the save is refused as a concurrency conflict.
        await db.Entry(version).ReloadAsync(cancellationToken);
        version.StackSource = StackSource.Infer;
        version.BaseCommitSha = baseCommit;
        var checkpoint = LifecycleState.Initial.Version;

        // Rule 8, FR-178: like a project created with "Infer", the version starts in analysis: its creation transition (from no
        // phase) goes into analysis, and no refinement → analysis transition is recorded.
        await SeedMoveAsync(services, db, project, Phase.Analysis, null, checkpoint, now, cancellationToken);
        var creation = await db.StateTransitions.SingleAsync(t => t.ProjectId == projectId && t.ReleaseVersionId == versionId && t.FromPhase == null, cancellationToken);
        creation.ToPhase = Phase.Analysis;

        var profile = StackProfile.Render(AnalysisDemoNarrative, AnalysisDemoProfile(baseCommit));
        db.Artifacts.Add(new Artifact
        {
            ProjectId = projectId,
            ReleaseVersionId = versionId,
            Type = SdlcArtifacts.StackProfile,
            Version = 1,
            Content = profile,
            ContentHash = ContentHash.Compute(profile),
            Status = ArtifactStatus.Draft,
            CheckpointAtCreation = checkpoint,
            CreatedByUserId = admin.Id,
            CreatedAt = now,
        });

        var importId = await AddDemoImportAsync(services, db, project, versionId, admin.Id, now, cancellationToken);
        db.AddEvent(EventTypes.DemoAnalysisProjectSeeded, projectId: null, new { projectId, importId }, SystemActor.Name, now);
        await db.SaveChangesAsync(cancellationToken);
        return projectId;
    }

    private const string AnalysisDemoNarrative =
        "## Findings\n\nSeeded for the demo: the frontend is React with Vite at the repository root (`package.json`, `index.html`, `src/main.tsx`). No server code was found, so the backend is left for you to answer.";

    /// <summary>The fixed id in the skeleton commit's <c>Tevrin-Step-Id</c> trailer (or, seeded before 0.8.0, <c>AIDE-Step-Id</c>), so a second seed run finds the commit instead of adding one.</summary>
    private static readonly Guid DemoSkeletonCommitId = Guid.Parse("0199a5ee-d000-7000-8000-00000000c0de");

    /// <summary>§9 (0.5.0): the analysis demo's code: a minimal Vite + React app at the root, matching the draft profile.</summary>
    internal static IReadOnlyList<ProducedFile> DemoSkeletonFiles { get; } =
    [
        new("package.json", """
            {
              "name": "weather-board",
              "private": true,
              "version": "0.1.0",
              "type": "module",
              "scripts": { "dev": "vite", "build": "vite build", "preview": "vite preview" },
              "dependencies": { "react": "^19.0.0", "react-dom": "^19.0.0" },
              "devDependencies": { "@vitejs/plugin-react": "^5.0.0", "vite": "^7.0.0" }
            }

            """),
        new("index.html", """
            <!doctype html>
            <html lang="en">
              <head>
                <meta charset="UTF-8" />
                <title>Weather Board</title>
              </head>
              <body>
                <div id="root"></div>
                <script type="module" src="/src/main.tsx"></script>
              </body>
            </html>

            """),
        new("src/main.tsx", """
            import { StrictMode } from 'react'
            import { createRoot } from 'react-dom/client'

            function App() {
              return <h1>Weather Board</h1>
            }

            createRoot(document.getElementById('root')!).render(
              <StrictMode>
                <App />
              </StrictMode>,
            )

            """),
    ];

    /// <summary>§9 (0.5.0): the analysis demo's profile: React with Vite at the root, the backend <c>unknown</c> with a question, no data layer, GitHub VCS.</summary>
    internal static StackProfileDocument AnalysisDemoProfile(string? baseCommitSha) => new()
    {
        BaseCommitSha = baseCommitSha,
        Layers = new StackProfileLayers(
            new StackProfileLayer
            {
                Option = "fe-react-vite",
                Path = StackPaths.Root,
                Status = StackProfileLayerStatus.Inferred,
                Confidence = StackProfileConfidence.High,
                Evidence = [new StackProfileEvidence("package.json", "react and vite"), new StackProfileEvidence("src/main.tsx", "the React root")],
            },
            StackProfileLayer.Unknown,
            new StackProfileLayer { Status = StackProfileLayerStatus.None, Confidence = StackProfileConfidence.Medium },
            new StackProfileLayer { Option = StackPinning.GitHubVcs, Status = StackProfileLayerStatus.Fixed, Confidence = StackProfileConfidence.High }),
        Questions = [new StackProfileQuestion(StackLayers.Backend, "No server code was found. Does the dashboard need a backend of its own (for example to keep the weather API key secret), or does it call the API directly?")],
    };

    /// <summary>
    /// §9 (0.5.0): a completed Fake Jira import of <see cref="DemoImportKeys"/> and the locked <c>source_items</c> version it wrote, as the
    /// import job would (normalised, children linked, rendered), but read from the Fake in-process, with no connection.
    /// </summary>
    private static async Task<Guid> AddDemoImportAsync(IServiceProvider services, TevrinDbContext db, Project project, Guid versionId, Guid adminId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var selection = new TrackerSelection { Keys = DemoImportKeys, ContainerId = FakeIssueTrackerProvider.DefaultContainer };
        var options = new TrackerImportOptions();
        var fake = new FakeIssueTrackerProvider(TrackerProvider.Jira, new FakeTrackerScript());
        var fetched = await fake.GetItemsAsync(new TrackerCredential("fake_seed"), selection, options, cancellationToken);
        var items = SourceItemLimits.LinkChildren([.. fetched.Select(i => SourceItemLimits.Normalize(i, options))]);
        var import = new TrackerImport
        {
            ProjectId = project.Id,
            ReleaseVersionId = versionId,
            Provider = TrackerProvider.Jira,
            Query = selection,
            Options = options,
            Status = TrackerImportStatus.Completed,
            Items = items,
            ItemCount = items.Count,
            CreatedBy = adminId,
            CreatedAt = now,
            CompletedAt = now,
        };
        var rendered = SourceItemsRenderer.Render([new SourceImportSnapshot(import.Id, import.Provider, import.CreatedAt, items)]);
        var snapshot = await services.GetRequiredService<SourceSnapshotWriter>().AddAsync(project, versionId, rendered.Markdown, adminId, now, cancellationToken);
        import.RenderedBytes = rendered.ByteCount;
        import.SourceArtifactId = snapshot.Id;
        db.TrackerImports.Add(import);
        return import.Id;
    }

    /// <summary>
    /// §9 (0.5.0): commits <see cref="DemoSkeletonFiles"/> on the version's branch of the Local repository (both created now if absent,
    /// so the work of the version builds on it) and returns
    /// that commit, the version's base: the Stack Analyst (Retry, Reject) then analyses real code. Idempotent: the commit carries a
    /// fixed step trailer, so a repeated run returns it. <c>null</c> when the repository can't be created (no git CLI).
    /// </summary>
    private static async Task<string?> SkeletonCommitAsync(IServiceProvider services, Guid projectId, CancellationToken cancellationToken)
    {
        try
        {
            var prepared = await services.GetRequiredService<WorkingCopyPreparer>().PrepareAsync(projectId, cancellationToken);
            if (prepared.IsFailure)
            {
                return null;
            }

            var message = new StepCommitMessage(
                "Add the Weather Board skeleton (Vite + React)",
                $"Seeded by the Tevrin dev seed for the stack inference demo.\n\n{CodeGeneration.StepTrailerLine(DemoSkeletonCommitId)}");
            var committed = await services.GetRequiredService<IWorkingCopies>()
                .CommitStepAsync(projectId, prepared.Value.Branch, DemoSkeletonCommitId, DemoSkeletonFiles, message, cancellationToken);
            return committed.Sha;
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
        {
            LogAnalysisRepositoryFailed(services.GetRequiredService<ILogger<DevSeeder>>(), ex, projectId);
            return null;
        }
    }

    /// <summary>
    /// FR-614: a seed shortcut moves the project's run (its state) to <paramref name="phase"/> at <paramref name="checkpoint"/>,
    /// with <paramref name="status"/> or the phase's status in the run's definition, and touches the project.
    /// </summary>
    private static async Task SeedMoveAsync(
        IServiceProvider services, TevrinDbContext db, Project project, Phase phase, ProjectStatus? status, int checkpoint, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lifecycle = services.GetRequiredService<Pipelines.SdlcLifecycle>();
        var build = await db.StateAsync(project, cancellationToken);
        var definition = lifecycle.DefinitionOf(build.Run);
        build.MoveTo(new LifecycleState(phase, status ?? SdlcStages.StatusFor(definition, phase), checkpoint), definition, now);
        project.UpdatedAt = now;
    }

    /// <summary>The seed shortcut into <paramref name="phase"/> at <paramref name="checkpoint"/>: one seeded transition from refinement.</summary>
    private static async Task EnterPhaseAsync(
        IServiceProvider services, TevrinDbContext db, Project project, Guid versionId, Phase phase, int checkpoint, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await SeedMoveAsync(services, db, project, phase, null, checkpoint, now, cancellationToken);
        db.StateTransitions.Add(new StateTransition
        {
            ProjectId = project.Id,
            ReleaseVersionId = versionId,
            FromPhase = Phase.Refinement,
            ToPhase = phase,
            Actor = SystemActor.Name,
            Reason = reason,
            Checkpoint = checkpoint,
            Kind = PipelineTransitionKinds.Advance, // a seeded forward shortcut
            CreatedAt = now,
        });
    }

    /// <summary>FR-123: the required extra spec section titles of <paramref name="version"/>'s composition.</summary>
    private static async Task<IReadOnlyList<string>> SpecSectionsAsync(IServiceProvider services, ReleaseVersion version, CancellationToken cancellationToken)
    {
        var resolved = await services.GetRequiredService<VersionStackLoader>().ForVersionAsync(version, cancellationToken, readBase: false);
        return resolved.Stack is { } stack ? [.. StackGuidance.SpecSections(stack).Select(t => t.Title)] : [];
    }

    private static void AddLockedArtifact(TevrinDbContext db, Project project, Guid versionId, string type, int checkpoint, string content, Guid authorId, DateTimeOffset now) =>
        db.Artifacts.Add(new Artifact
        {
            ProjectId = project.Id,
            ReleaseVersionId = versionId,
            Type = type,
            Version = 1,
            Content = content,
            ContentHash = ContentHash.Compute(content),
            Status = ArtifactStatus.Locked,
            CheckpointAtCreation = checkpoint,
            CreatedByUserId = authorId,
            ApprovedBy = authorId,
            ApprovedAt = now,
            CreatedAt = now,
        });

    private static string PresetDemoRequest() =>
        $"# {DemoPresetProjectName}\n\n## Summary\n{DemoPresetIdea}\n\n## Users and roles\n- **Visitor**: searches recipes and keeps favourites in this browser.\n\n## Core features\n**Must**\n- Search recipes by name and list the results.\n- View a recipe's ingredients and steps.\n- Save and remove favourites (kept in the browser).\n- Show clear loading, empty and error states.\n\n## Out of scope\n- Accounts and a database of its own.\n";

    private static string BaasDemoRequest() =>
        $"# {DemoBaasProjectName}\n\n## Summary\n{DemoBaasIdea}\n\n## Users and roles\n- **User**: signs in and manages their own notes.\n\n## Core features\n**Must**\n- Sign in with email.\n- Create, edit, tag and delete notes.\n- Search notes by text and tag.\n- Nobody else can read a user's notes.\n\n## Out of scope\n- Sharing notes.\n";

    /// <summary>A valid specification (FR-123): the eleven sections, FR-1–FR-4 with criteria, and the composition's sections.</summary>
    private static string PresetDemoSpecification(IReadOnlyList<string> stackSections)
    {
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Overview"] = "Demo: Recipe Finder lets visitors search a public recipe API, view recipes and keep favourites in the browser.",
            ["Functional Requirements"] = "- **FR-1** Search recipes. Given a query, when the visitor searches, then matching recipes are listed.\n- **FR-2** List results with loading, empty and error states. Given no matches, when the search finishes, then an empty state is shown.\n- **FR-3** View a recipe. Given a recipe id, when it is opened, then its ingredients and steps are shown; an unknown id shows not found.\n- **FR-4** Favourites. Given a recipe, when the visitor saves it, then it appears in the favourites list after a reload.",
            ["Technical Architecture"] = "Next.js (App Router) with TypeScript strict and Tailwind; BFF route handlers under app/api call the recipe API.\n\n### Dependencies\n- next\n- react\n- react-dom\n- zod\n- vitest\n- @playwright/test",
            ["Data Models"] = "**Recipe**: `id` (string), `title` (string), `ingredients` (string[]), `steps` (string[]). **Favourite**: `recipeId` (string), `savedAt` (ISO timestamp).",
            ["API Contracts"] = "| Method | Path | Success | Errors |\n| --- | --- | --- | --- |\n| GET | /api/recipes | 200 list | 400, 502 |\n| GET | /api/recipes/{id} | 200 recipe | 404, 502 |",
            ["Feature Specifications"] = "Queries are trimmed (1–100 characters). Favourites live in localStorage.",
            ["Design System & UI/UX"] = "A search page and a recipe page; 44 px tap targets, WCAG AA contrast, works at 360 px wide.",
            ["Security & Authentication"] = "No accounts. The recipe API key, if any, stays server-side in route handlers.",
            ["Testing Strategy"] = "Vitest for the pure rules and route handlers (mocked upstream), Playwright for search, view and favourites.",
            ["Deployment & Infrastructure"] = "Vercel, from GitHub; environment variables per the Environment Variables section.",
            ["Open Questions"] = "- Which recipe API to use: default to a free public API with a server-side key.",
        };
        var sections = SpecSections.Required.Select((title, i) => $"## {i + 1}. {title}\n{bodies.GetValueOrDefault(title, title)}");
        var extra = stackSections.Select(title => $"## {title}\n{title} of {DemoPresetProjectName}: see the requirements and API contracts above.");
        return string.Join("\n\n", sections.Concat(extra)) + "\n";
    }
}
