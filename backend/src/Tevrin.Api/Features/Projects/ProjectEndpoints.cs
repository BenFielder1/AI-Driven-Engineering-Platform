using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.GitHub;
using Tevrin.Api.Features.Release;
using Tevrin.Api.Features.Review;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Access;
using Tevrin.Domain.Artifacts;
using Tevrin.Domain.Common;
using Tevrin.Domain.Deployments;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Releases;
using Tevrin.Domain.Review;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-5–FR-7: projects (§6 <c>/api/projects</c>, <c>/:id</c>, <c>/:id/state</c>). Access follows the §2 matrix via
/// <c>IProjectAccess</c>: non-members get 404 (Admins see every project), members below the required role get 403.
/// </summary>
public static partial class ProjectEndpoints
{

    public static IEndpointRouteBuilder MapProjectEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects")
            .WithTags("Projects")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/", ListProjects)
            .WithName("ListProjects")
            .WithSummary("The caller's projects (every project for Admins), paged. FR-440: SDLC projects unless kind=engine (kind=app lists nothing); rows carry kind and, for engine projects, their pack. Search by name, phase, status, has-a-version-in-development and pack (FR-117: the current version's stack composition uses that pack id, e.g. be-aspnet or deploy-vercel) filters and sorting. Rows carry the released and in-development version badges (FR-62) and, as history, the retired preset a migrated version was pinned to (FR-129).")
            .Produces<PagedResult<ProjectSummaryDto>>()
            .ProducesValidationProblem();

        group.MapGet("/kpis", GetProjectKpis)
            .WithName("GetProjectKpis")
            .WithSummary("§7.2: the projects-list KPI row over the caller's projects (every project for Admins) matching the same search, phase, status, hasDevelopmentVersion and pack filters as ListProjects: total, active (not released), inReview (status reviewing), awaitingGates (pending gates across those projects) and released (status released).")
            .Produces<ProjectKpisDto>()
            .ProducesValidationProblem();

        group.MapPost("/", CreateProject)
            .WithName("CreateProject")
            .WithSummary("Create a project from the wizard; the caller becomes its Owner. Omitted settings take the FR-5 defaults. source (FR-73) is scratch (default: initialVersion, FR-66, default 0.1.0, is the first release version, in development) or import (import {releasedTag (null: never released), developmentVersion}; idea is the version's request; git.localSourcePath for a local import where Git:Local:ImportRoot is set). git.mode (FR-82, FR-86; 0.1.0 alias git.provider) is github_app (installationId + repoFullName), github_pat (repoUrl + token) or local. 400 VERSION_INVALID, TAG_NOT_FOUND; 409 VERSION_NOT_GREATER, TAG_EXISTS, GITHUB_APP_NOT_INSTALLED when the App can't access the picked repo. An import creates an imported release version for the released tag (unless never released) and the version to develop, based on that tag's commit (or the default branch head); a version with existing code (an import, or a scratch project on a repository with code, FR-86) queues the Repository Analyst (FR-70). stack (FR-114–FR-117, optional; omitted: No stack (general)) is the stack composition, validated like POST /api/stack/validate (400 STACK_INCOMPATIBLE with violations) plus R5 (the VCS layer is the repository's host, set from it when omitted: 400 VCS_MISMATCH), and pinned with the catalog version and hash. deployment (FR-88, optional) sets up Vercel with one of the caller's own Vercel connections (403 CREDENTIAL_NOT_OWNER, 404 NOT_FOUND) and an existing (vercelProjectId) or new (create) Vercel project; 409 PLATFORM_GIT_NOT_CONNECTED, PLATFORM_PLAN_LIMIT. llm (FR-159, optional) sets the LLM provider, model(s) and connection (one of the caller's own: 403 CREDENTIAL_NOT_OWNER, 404 NOT_FOUND); a provider that is disabled on this server or not usable by the caller, or no usable provider when llm is omitted: 400 LLM_PROVIDER_UNAVAILABLE. sourceImports (FR-171, optional) queues a tracker_import job per entry with the project; a failed import never blocks creation. stackSource infer (FR-178) starts the version in the analysis phase with no stack: the Stack Analyst writes a stack_profile after the Repository Analyst (400 STACK_INFER_NO_CODE when the repository has no code; stack or deployment alongside: 400 VALIDATION).")
            .Produces<ProjectDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .WithRetryAfterOn429()
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION, VERSION_INVALID (initialVersion, import.developmentVersion or import.releasedTag), TAG_NOT_FOUND (import: the released tag isn't in the repository), STACK_INCOMPATIBLE (violations extension), VCS_MISMATCH, LLM_PROVIDER_UNAVAILABLE (llm: provider disabled or not usable by the caller) SOURCE_ITEMS_TOO_LARGE (sourceImports: over 200 ticked keys) or STACK_INFER_NO_CODE (stackSource infer on a repository with no code)"),
                (StatusCodes.Status403Forbidden, "FORBIDDEN (github_app: the caller's GitHub account can't push to the repository) or CREDENTIAL_NOT_OWNER (deployment: another user's Vercel connection; llm: another user's LLM connection; sourceImports: another user's tracker connection)"),
                (StatusCodes.Status404NotFound, "NOT_FOUND (import with github_pat: the repository doesn't exist or the token can't see it; deployment: unknown Vercel connection or project; llm: unknown LLM connection)"),
                (StatusCodes.Status409Conflict, "GITHUB_APP_NOT_INSTALLED (extension installUrl) or GITHUB_NOT_CONNECTED (github_app); import: VERSION_NOT_GREATER (developmentVersion not above the released tag) or TAG_EXISTS (the development version's tag exists); deployment: PLATFORM_GIT_NOT_CONNECTED (extensions platform, installUrl) or PLATFORM_PLAN_LIMIT"),
                (StatusCodes.Status429TooManyRequests, "GITHUB_RATE_LIMITED (Retry-After: seconds until GitHub's rate-limit reset)"),
                (StatusCodes.Status502BadGateway, "UPSTREAM_ERROR (GitHub failed or couldn't be reached)"));

        group.MapGet("/{id:guid}", GetProject)
            .WithName("GetProject")
            .WithSummary("A project (members and Admins; 404 for anyone else).")
            .Produces<ProjectDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/{id:guid}", UpdateProject)
            .WithName("UpdateProject")
            .WithSummary("Edit name, description (FR-441), approval mode, threshold and limits (Owner). 409 CONFLICT on a concurrent edit.")
            .Produces<ProjectDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeleteProject)
            .WithName("DeleteProject")
            .WithSummary("Delete a project and everything it owns (Owner). §4.101: 409 CONFLICT for an engine project whose pack has a listed or unlisted listing (withdraw it first).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{id:guid}/state", GetProjectState)
            .WithName("GetProjectState")
            .WithSummary("Phase, status, version, artifact summary, execution counts, review state and pending gates (members).")
            .Produces<ProjectStateDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Results<Created<ProjectDto>, ValidationProblem, ProblemHttpResult>> CreateProject(
        CreateProjectRequest request,
        ICurrentUser currentUser,
        ProjectCreator creator,
        Stack.RetiredPresets presets,
        Infrastructure.GitHub.IGitHubAppStore apps,
        TevrinDbContext db,
        Deployments.DeploymentAccess deploymentAccess,
        Deployments.DeploymentSettingsService deploymentSettings,
        CancellationToken cancellationToken)
    {
        // FR-178: checked before the deployment step below calls a platform.
        var stackSource = ProjectRules.ValidateStackSource(request.StackSource, request.Stack is not null, request.Deployment is not null);
        if (stackSource.IsFailure)
        {
            return ApiProblems.Validation(stackSource.Error!);
        }

        Deployments.PreparedDeployment? preparedDeployment = null;
        if (request.Deployment is { } deployment)
        {
            // FR-88 (wizard Deployment step): validated, the connection must be the caller's own, and Vercel is asked
            // (link or create the Vercel project) before the project is created, so a refusal saves nothing.
            var git = request.Git.ModeSent || request.Git.ProviderSent
                ? (request.Git.ModeSent ? request.Git.Mode : request.Git.Provider)
                : GitProvider.GithubApp;
            var validation = DeploymentSettingsRules.Validate(
                deployment.Provider,
                deployment.ConnectionId,
                deployment.VercelProjectId,
                deployment.Create is not null,
                deployment.Create?.Name,
                deployment.Create?.RootDirectory,
                git,
                allowFake: deploymentAccess.UsesFake,
                requireConnection: true,
                fieldPrefix: "deployment.");
            if (validation.IsFailure)
            {
                return ApiProblems.Validation(validation.Error!);
            }

            if (await Deployments.DeploymentEndpoints.CanBindAsync(db, currentUser.RequiredUserId, deployment.ConnectionId, cancellationToken, "deployment.connectionId") is { } bindProblem)
            {
                return bindProblem;
            }

            var repoFullName = git switch
            {
                GitProvider.GithubApp => request.Git.RepoFullName,
                GitProvider.GithubPat when ProjectSettingsRules.TryParseGitHubRepo(request.Git.RepoUrl, out var repo) => $"{repo.Owner}/{repo.Name}",
                _ => null,
            };
            var prepared = await deploymentSettings.PrepareAsync(
                deployment.Provider, deployment.ConnectionId, deployment.VercelProjectId, deployment.Create, repoFullName, "deployment.", cancellationToken);
            if (prepared.IsFailure)
            {
                return prepared.Error!.Code == ErrorCodes.Validation
                    ? ApiProblems.Validation(prepared.Error!)
                    : Deployments.DeploymentSettingsService.Problem(prepared.Error!);
            }

            preparedDeployment = prepared.Value;
        }

        var created = await creator.CreateAsync(request, currentUser.RequiredUserId, currentUser.Actor, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error!.Code == ErrorCodes.Validation
                ? ApiProblems.Validation(created.Error!)
                : await GitHubResults.ProblemAsync(created.Error!, apps, cancellationToken);
        }

        var project = created.Value;
        if (preparedDeployment is not null)
        {
            await deploymentSettings.ApplyAsync(project.Id, currentUser.RequiredUserId, preparedDeployment, bindConnection: true, currentUser.Actor, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.Created(
            $"/api/projects/{project.Id}",
            ProjectMapping.ToDto(
                project,
                await ProjectLifecycle.ReadAsync(db, project, cancellationToken),
                ProjectRole.Owner,
                await presets.ForProjectAsync(project.Id, cancellationToken),
                preparedDeployment is not null,
                previewMigrationsEnabled: false));
    }

    private static async Task<Results<Ok<ProjectDto>, ProblemHttpResult>> GetProject(
        Guid id,
        IProjectAccess access,
        TevrinDbContext db,
        Stack.RetiredPresets presets,
        Databases.MigrationRunService migrations,
        ICurrentUser currentUser,
        SystemRoleLookup roles,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        return project is null
            ? ApiProblems.NotFound("The project was not found.")
            : TypedResults.Ok(ProjectMapping.ToDto(
                project,
                await ProjectLifecycle.ReadAsync(db, project, cancellationToken),
                grant.Value.ProjectRole,
                await presets.ForProjectAsync(id, cancellationToken),
                await DeploymentsEnabledAsync(db, id, cancellationToken),
                await migrations.HasMigrationStepAsync(id, DeploymentEnvironment.Preview, cancellationToken),
                await ProjectPacks.DtoAsync(db, project.PackId, cancellationToken)) with
            {
                MovedTo = await ProjectMoves.MovedToAsync(db, roles, currentUser, id, project.Kind, cancellationToken),
            });
    }

    private static async Task<Results<Ok<ProjectDto>, ValidationProblem, ProblemHttpResult>> UpdateProject(
        Guid id,
        UpdateProjectRequest request,
        IProjectAccess access,
        ICurrentUser currentUser,
        TevrinDbContext db,
        Stack.RetiredPresets presets,
        Databases.MigrationRunService migrations,
        TimeProvider time,
        ILoggerFactory loggers,
        SystemRoleLookup roles,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.ChangeSettings, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var validation = ProjectRules.ValidateUpdate(request.Name, request.ComplianceThreshold, request.TokenBudget, request.ClearTokenBudget);
        if (validation.IsFailure)
        {
            return ApiProblems.Validation(validation.Error!);
        }

        if (request.MaxBuildFixAttempts is { } attempts && !Domain.Execution.BuildCheckRules.IsValidMaxAttempts(attempts))
        {
            // FR-258: 0–10 (the request's range attribute normally answers first).
            return ApiProblems.Validation(new Dictionary<string, string[]> { ["maxBuildFixAttempts"] = ["Build fix attempts must be between 0 and 10."] });
        }

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (project is null)
        {
            return ApiProblems.NotFound("The project was not found.");
        }

        var changes = new List<string>();
        void Set<T>(string field, T current, T? requested, Action<T> apply)
            where T : struct
        {
            if (requested is { } value && !EqualityComparer<T>.Default.Equals(current, value))
            {
                apply(value);
                changes.Add(field);
            }
        }

        if (request.Name?.Trim() is { } name && name != project.Name)
        {
            project.Name = name;
            changes.Add("name");
        }

        // FR-441, FR-442: the description (an empty string clears it).
        if (request.Description is { } sent && (string.IsNullOrWhiteSpace(sent) ? null : sent.Trim()) is var description && description != project.Description)
        {
            project.Description = description;
            changes.Add("description");
        }

        // FR-614: a Build project's approval mode is on its run (read only when one is sent, so other edits never need the run);
        // an engine project keeps its default for new runs.
        if (project.Kind == ProjectKind.Sdlc && request.ApprovalMode is not null)
        {
            var build = await db.StateAsync(project, cancellationToken);
            Set("approvalMode", build.ApprovalMode, request.ApprovalMode, v => build.ApprovalMode = v);
        }
        else if (project.Kind != ProjectKind.Sdlc)
        {
            Set("approvalMode", project.DefaultApprovalMode ?? ProjectDefaults.Mode, request.ApprovalMode, v => project.DefaultApprovalMode = v);
        }

        Set("complianceThreshold", project.ComplianceThreshold, request.ComplianceThreshold, v => project.ComplianceThreshold = v);
        Set("maxFilesPerStep", project.MaxFilesPerStep, request.MaxFilesPerStep, v => project.MaxFilesPerStep = v);
        Set("maxReviewCycles", project.MaxReviewCycles, request.MaxReviewCycles, v => project.MaxReviewCycles = v);
        Set("maxBuildFixAttempts", project.MaxBuildFixAttempts, request.MaxBuildFixAttempts, v => project.MaxBuildFixAttempts = v);
        Set("maxParallelSteps", project.MaxParallelSteps, request.MaxParallelSteps, v => project.MaxParallelSteps = v);
        Set("maxStepToolCalls", project.MaxStepToolCalls, request.MaxStepToolCalls, v => project.MaxStepToolCalls = v);
        if (request.ClearTokenBudget && project.TokenBudget is not null)
        {
            project.TokenBudget = null;
            changes.Add("tokenBudget");
        }
        else
        {
            Set("tokenBudget", project.TokenBudget ?? 0, request.TokenBudget, v => project.TokenBudget = v);
        }

        if (changes.Count > 0)
        {
            var now = time.GetUtcNow();
            project.UpdatedAt = now;
            db.AddEvent(EventTypes.ProjectUpdated, project.Id, new { projectId = project.Id, changes }, currentUser.Actor, now);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ConcurrentEdit();
            }

            var logger = loggers.CreateLogger(typeof(ProjectEndpoints));
            LogUpdated(logger, project.Id, changes);
        }

        return TypedResults.Ok(ProjectMapping.ToDto(
            project,
            await ProjectLifecycle.ReadAsync(db, project, cancellationToken),
            grant.Value.ProjectRole,
            await presets.ForProjectAsync(id, cancellationToken),
            await DeploymentsEnabledAsync(db, id, cancellationToken),
            await migrations.HasMigrationStepAsync(id, DeploymentEnvironment.Preview, cancellationToken),
            await ProjectPacks.DtoAsync(db, project.PackId, cancellationToken)) with
        {
            MovedTo = await ProjectMoves.MovedToAsync(db, roles, currentUser, id, project.Kind, cancellationToken),
        });
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteProject(
        Guid id,
        IProjectAccess access,
        ICurrentUser currentUser,
        TevrinDbContext db,
        IWorkspaceStore workspaces,
        Execution.StepRunRegistry stepRuns,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.DeleteProject, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (project is null)
        {
            return ApiProblems.NotFound("The project was not found.");
        }

        // §4.101, FR-481 (M101): an engine project whose published pack (slug set) has a listed or unlisted listing is
        // refused: withdraw it first, so apps using the pack aren't cut off by a delete. A listing edited before the first
        // publish doesn't count (an unpublished pack can't be withdrawn).
        if (await db.PackListings.AsNoTracking().AnyAsync(
                l => l.Status != PackListingStatus.Withdrawn && db.Packs.Any(p => p.Id == l.PackId && p.ProjectId == id && p.Slug != null), cancellationToken))
        {
            return ApiProblems.Of(ErrorCodes.Conflict, "This project's pack is published. Withdraw it before deleting the project.");
        }

        // Everything the project owns goes with it (FK cascades); the audit record outlives it with no project_id.
        db.Projects.Remove(project);
        db.AddEvent(
            EventTypes.ProjectDeleted,
            null,
            new { projectId = project.Id, name = project.Name, slug = project.Slug },
            currentUser.Actor,
            time.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConcurrentEdit();
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.ForeignKeyViolation })
        {
            // Something outside the project still refers to it (e.g. a pack version a run elsewhere pins): 409, not 500.
            return ApiProblems.Of(ErrorCodes.Conflict, "Something else still uses this project, so it can't be deleted yet.");
        }

        await stepRuns.StopProjectAsync(project.Id); // §4.137: their worktrees are in the workspace
        workspaces.TryDelete(project.Id);
        var logger = loggers.CreateLogger(typeof(ProjectEndpoints));
        LogDeleted(logger, project.Id);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<ProjectStateDto>, ProblemHttpResult>> GetProjectState(
        Guid id,
        IProjectAccess access,
        TevrinDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var state = await LoadStateAsync(db, id, time, cancellationToken);
        return state is null ? ApiProblems.NotFound("The project was not found.") : TypedResults.Ok(state);
    }

    /// <summary>The §6 project state, read from the database (no tracking); <c>null</c> if the project doesn't exist.</summary>
    internal static async Task<ProjectStateDto?> LoadStateAsync(TevrinDbContext db, Guid id, TimeProvider time, CancellationToken cancellationToken)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (project is null)
        {
            return null;
        }

        // §4.10: the state is that of the current release version (in development, else the latest released); FR-614: it is
        // held on that version's run.
        var versionId = project.CurrentReleaseVersionId ?? await db.CurrentReleaseVersionIdAsync(id, cancellationToken);
        var lifecycle = await ProjectLifecycle.ReadAsync(db, project, cancellationToken);
        var versionRows = await db.ReleaseVersions.AsNoTracking()
            .Where(v => v.ProjectId == id)
            .Select(v => new ReleaseVersionRow(v.Version, v.Status))
            .ToListAsync(cancellationToken);
        var artifacts = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.ProjectId == id && a.ReleaseVersionId == versionId)
            .Select(a => new { a.Id, a.Type, a.Version, a.Status, a.CreatedAt })
            .ToListAsync(cancellationToken);
        var artifactStates = SdlcArtifactRules.All
            .Select(type =>
            {
                var versions = artifacts.Where(a => a.Type == type).ToList();
                var latest = versions.MaxBy(a => a.Version);
                return new ArtifactStateDto(
                    type,
                    latest?.Version,
                    latest?.Status,
                    ArtifactRules.Current(versions.Select(a => new ArtifactVersion(a.Version, a.Status))));
            })
            .ToList();

        // The current plan: the most recently created locked plan (implementation plan, or the optimisation plan of
        // a review cycle). An approved new implementation plan invalidates the optimisation plan (§4.4).
        var currentPlanId = artifacts
            .Where(a => a.Status == ArtifactStatus.Locked && a.Type is SdlcArtifacts.ImplementationPlan or SdlcArtifacts.OptimizationPlan)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Select(a => (Guid?)a.Id)
            .FirstOrDefault();
        var stepCounts = currentPlanId is { } planId
            ? await db.ExecutionSteps.AsNoTracking()
                .Where(s => s.PlanArtifactId == planId)
                .GroupBy(s => s.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Status, g => g.Count, cancellationToken)
            : [];
        int Count(StepStatus s) => stepCounts.GetValueOrDefault(s);
        var execution = new ExecutionCountsDto(
            stepCounts.Values.Sum(),
            Count(StepStatus.Pending),
            Count(StepStatus.InProgress),
            Count(StepStatus.Completed),
            Count(StepStatus.Rejected),
            Count(StepStatus.Blocked));

        // Reports undone by a rollback are not in the current review timeline (§4.8).
        var report = await ReviewTimeline.Current(db, project.Id, project.CurrentReleaseVersionId, lifecycle.Checkpoint, project.LastRollbackAt)
            .NewestFirst()
            .Select(r => new { r.Score, r.Decision, r.DriftLevel })
            .FirstOrDefaultAsync(cancellationToken);
        var review = new ReviewStateDto(
            lifecycle.ReviewCycle,
            project.MaxReviewCycles + lifecycle.ExtraReviewCycles,
            report?.Score,
            report?.Decision,
            report?.DriftLevel,
            ReviewStatusRules.Status(
                await db.Jobs.AsNoTracking()
                    .Where(j => j.ProjectId == id && j.Type == SdlcJobTypes.Review)
                    .OrderByDescending(j => j.CreatedAt)
                    .ThenByDescending(j => j.Id)
                    .Select(j => (JobStatus?)j.Status)
                    .FirstOrDefaultAsync(cancellationToken),
                lifecycle.ReviewCycle));

        var now = time.GetUtcNow();
        var gates = await db.ApprovalGates.Sdlc().AsNoTracking()
            .Where(g => g.ProjectId == id && g.Status == GateStatus.Pending)
            .OrderBy(g => g.CreatedAt)
            .Select(g => new { g.Id, g.Type, g.CreatedAt, g.Overdue })
            .ToListAsync(cancellationToken);
        var pendingGates = gates
            .Select(g => new GateSummaryDto(g.Id, g.Type, g.CreatedAt, g.Overdue || now - g.CreatedAt >= GateTimers.OverdueAfter))
            .ToList();

        return new ProjectStateDto(
            project.Id,
            lifecycle.Phase,
            lifecycle.Status,
            lifecycle.Checkpoint,
            versionId,
            project.ReleasedVersion,
            project.DevelopmentVersion,
            ReleaseVersionRules.SuggestNext(versionRows).ToString(),
            project.ExecutionPaused,
            artifactStates,
            execution,
            review,
            pendingGates,
            project.TokensUsed,
            project.TokenBudget,
            ExecutionRules.Status(
                [.. stepCounts.Where(c => c.Key != StepStatus.Invalidated).SelectMany(c => Enumerable.Repeat(c.Key, c.Value))],
                project.ExecutionPaused,
                await Execution.ExecutionQueries.JobActiveAsync(db, id, cancellationToken)),
            await Git.PullRequestReader.SummaryAsync(db, id, cancellationToken),
            await db.Releases.AsNoTracking()
                .Where(r => r.ProjectId == id && r.ReleaseVersionId == versionId)
                .OrderByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(cancellationToken) is { } latestRelease
                ? ReleaseRecords.ToSummary(latestRelease, project.MergeStrategy)
                : null,
            LatestDeployment: await Deployments.DeploymentReader.LatestAsync(db, id, cancellationToken),
            ProductionUrls: await Deployments.DeploymentReader.ProductionUrlsAsync(db, id, cancellationToken));
    }

    /// <summary>FR-88, §7.2: the project has deployment settings, so its navigation shows Deployments.</summary>
    internal static Task<bool> DeploymentsEnabledAsync(TevrinDbContext db, Guid projectId, CancellationToken cancellationToken) =>
        db.DeploymentTargets.AsNoTracking().AnyAsync(t => t.ProjectId == projectId, cancellationToken);

    internal static ProblemHttpResult ConcurrentEdit() =>
        ApiProblems.Of(ErrorCodes.Conflict, "The project was changed by someone else. Reload and try again.");

    [LoggerMessage(Level = LogLevel.Information, Message = "Project {ProjectId} updated ({Changes})")]
    private static partial void LogUpdated(ILogger logger, Guid projectId, List<string> changes);

    [LoggerMessage(Level = LogLevel.Information, Message = "Project {ProjectId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid projectId);
}
