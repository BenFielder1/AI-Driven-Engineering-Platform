using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Versions;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// A file a step declares it creates or modifies (FR-29). <c>protected</c> marks a protected path (§4.6: .git/, .aide/, CI
/// workflows, lockfiles, .env files) — only an Owner-edited plan can declare one; the step may then write it.
/// </summary>
public sealed record DeclaredFileDto(string Path, FileAction Action, bool Protected);

/// <summary>A Guardian violation recorded on a step's last rejected attempt (§4.6, FR-32). Never contains secret values.</summary>
public sealed record StepViolationDto(GuardianCheck Check, string Code, ViolationSeverity Severity, string Message, string? Path);

/// <summary>
/// One execution step of a plan version (FR-30–FR-34): the plan step (number, title, task, declared files, dependencies on
/// earlier step numbers, user instructions) and its progress — status, attempt, the last attempt's violations, and the
/// branch and commit once accepted. <c>commitUrl</c> links the commit on GitHub; it is <c>null</c> for the Local provider
/// (no remote) and before the step is committed. FR-256, FR-259: <c>origin</c> is <c>plan</c> for the plan's own steps and
/// <c>build_fix</c> for steps planned after a failed build check; <c>buildCheckAttempt</c> is that check's attempt (the
/// "Build fix · attempt n" badge), <c>null</c> for plan steps. D-0.6.1-23: <c>buildCheckId</c> is the id of that check (to
/// join a fix step to its build check item), <c>null</c> for plan steps.
/// </summary>
public sealed record ExecutionStepDto(
    Guid Id,
    int Number,
    string Title,
    string Task,
    IReadOnlyList<DeclaredFileDto> DeclaredFiles,
    IReadOnlyList<int> Dependencies,
    string? UserInstructions,
    StepStatus Status,
    int Attempt,
    IReadOnlyList<StepViolationDto>? Violations,
    string? BranchName,
    string? CommitSha,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<FileManifestEntryDto>? FileManifest,
    string? CommitUrl,
    StepOrigin Origin,
    int? BuildCheckAttempt,
    Guid? BuildCheckId)
{
    /// <summary>FR-632: how often the current attempt was continued in a new conversation after it reached a limit.</summary>
    public int Continuations { get; init; }

    /// <summary>
    /// FR-637: how often in a row the step's finished change didn't fit the branch. While the step is <c>pending</c> or
    /// <c>in_progress</c>, above 0 means that it runs again (or will) for that reason, from 2 with no other step beside it. 0 once
    /// it is completed, unblocked or reset.
    /// </summary>
    public int JoinFailures { get; init; }

    /// <summary>FR-635: the specification headings the plan names for the step; <c>null</c> when it doesn't say.</summary>
    public IReadOnlyList<string>? Sections { get; init; }

    /// <summary>FR-635: the files the step reads but doesn't change; <c>null</c> when the plan doesn't say.</summary>
    public IReadOnlyList<string>? Read { get; init; }

    /// <summary>FR-635: the shared resources the step uses (e.g. the lockfile); <c>null</c> when the plan doesn't say.</summary>
    public IReadOnlyList<string>? Shared { get; init; }

    /// <summary>FR-638: why the step hasn't started; <c>null</c> when it has, starts next, or its plan isn't being executed.</summary>
    public StepWaitDto? Waits { get; init; }
}

/// <summary>A file an accepted step wrote (FR-34), with the SHA-256 of its content.</summary>
public sealed record FileManifestEntryDto(string Path, FileAction Action, string ContentHash)
{
    /// <summary>FR-630: <c>true</c> when the step removed the file (<c>action</c> is the declared one); else <c>null</c>.</summary>
    public bool? Deleted { get; init; }

    internal static FileManifestEntryDto Of(FileManifestEntry entry) => new(entry.Path, entry.Action, entry.ContentHash) { Deleted = entry.Deleted };
}

/// <summary>
/// The execution runner's state after a start/pause/resume request (FR-31, FR-37). <c>paused</c> is the project's pause flag;
/// <c>currentStepNumber</c> is the lowest step <c>in_progress</c>, if any (FR-638: <c>runningStepNumbers</c> has all of them); <c>counts</c> are over the current plan version's steps.
/// </summary>
public sealed record ExecutionStateDto(
    ExecutionRunStatus Status,
    bool Paused,
    int? CurrentStepNumber,
    ExecutionCountsDto Counts)
{
    /// <summary>FR-638: the numbers of every step in progress, lowest first.</summary>
    public IReadOnlyList<int> RunningStepNumbers { get; init; } = [];
}

/// <summary>The plan version the steps belong to.</summary>
public sealed record ExecutionPlanDto(Guid ArtifactId, [WireEnum(typeof(SdlcArtifacts))] string Type, int Version, ArtifactStatus Status);

/// <summary>A plan version's execution steps in step order (FR-30); <c>plan</c> is <c>null</c> (and no steps) before any plan is approved.</summary>
public sealed record ExecutionStepsDto(ExecutionPlanDto? Plan, IReadOnlyList<ExecutionStepDto> Steps)
{
    /// <summary>The lowest step in progress, if any.</summary>
    public int? CurrentStepNumber { get; init; }

    /// <summary>FR-638: the numbers of every step in progress, lowest first.</summary>
    public IReadOnlyList<int> RunningStepNumbers { get; init; } = [];
}

/// <summary>FR-30–FR-34: execution of a project's plan (§6 <c>/api/projects/:id/execution</c>).</summary>
public static class ExecutionEndpoints
{
    public static IEndpointRouteBuilder MapExecutionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects/{id:guid}/execution").ForSdlcProjectsOnly() // FR-442
            .WithTags("Execution")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/steps", ListExecutionSteps)
            .WithName("ListExecutionSteps")
            .WithSummary("The execution steps of a plan version, in step order (members). Without planType and planVersion this is the current plan: the most recently locked plan that owns steps (the implementation plan, or the optimisation plan of a review cycle); `plan` names its type and version. With planType only, that type's highest locked version; with planVersion, that version of planType (default implementation_plan). With no locked plan the result has no plan and no steps.")
            .Produces<ExecutionStepsDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: unknown planType, or planVersion below 1."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project, or the requested plan version."));

        group.MapGet("/runs", ListExecutionRuns)
            .WithName("ListExecutionRuns")
            .WithSummary("Every execution run of a release version (default: the version in development, else the latest released), members (FR-57): the development run (the implementation plan's steps) first, then one review-fix run per review cycle (that cycle's optimisation plan's steps) by cycle; runs of invalidated plans are flagged superseded.")
            .Produces<IReadOnlyList<ExecutionRunDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions((StatusCodes.Status404NotFound, "NOT_FOUND: the project, or the release version in this project."));

        group.MapGet("/steps/{stepId:guid}/attempts", ListStepAttempts)
            .WithName("ListStepAttempts")
            .WithSummary("The attempt history of an execution step, oldest first (members, FR-57): outcome, Guardian violations and warnings, produced files, the agent run (model, tokens, duration) and its repo tool calls.")
            .Produces<IReadOnlyList<StepAttemptDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions((StatusCodes.Status404NotFound, "NOT_FOUND: the project, or the step in this project."));

        group.MapPost("/start", StartExecution)
            .WithName("StartExecution")
            .WithSummary("Start execution (Contributor or Owner): prepares the working copy and project branch if needed, clears the pause flag and queues the next runnable step of the current plan (FR-31, FR-35). Returns 202 with the execution state; progress arrives over the live channel. 409 PHASE_PRECONDITION_FAILED, BUDGET_EXCEEDED, CONFLICT.")
            .WithExecutionControlResponses("PHASE_PRECONDITION_FAILED (not in execution, no locked plan, or nothing runnable), BUDGET_EXCEEDED (token budget used up), CONFLICT (a concurrent change), or FR-610 PROVIDER_NOT_CONFIGURED / MODEL_UNAVAILABLE.");

        group.MapPost("/pause", PauseExecution)
            .WithName("PauseExecution")
            .WithSummary("Pause execution (Contributor or Owner): a running step finishes, but no new step starts until resumed (FR-37). Idempotent. Returns 202 with the execution state.")
            .WithExecutionControlResponses("PHASE_PRECONDITION_FAILED (not in execution) or CONFLICT (a concurrent change).");

        group.MapPost("/resume", ResumeExecution)
            .WithName("ResumeExecution")
            .WithSummary("Resume paused execution (Contributor or Owner): clears the pause flag and queues the next runnable step (FR-37). Returns 202 with the execution state.")
            .WithExecutionControlResponses("PHASE_PRECONDITION_FAILED (not in execution), BUDGET_EXCEEDED (token budget used up), CONFLICT (a concurrent change), or FR-610 PROVIDER_NOT_CONFIGURED / MODEL_UNAVAILABLE.");

        return app;
    }

    private static async Task<Results<Ok<ExecutionStepsDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> ListExecutionSteps(
        Guid id,
        IProjectAccess access,
        TevrinDbContext db,
        StepScheduler scheduler,
        CancellationToken cancellationToken,
        [Range(1, int.MaxValue)] int? planVersion = null,
        [WireEnum(typeof(SdlcArtifacts))] string? planType = null,
        Guid? releaseVersionId = null)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var scope = await ReleaseVersionScope.ResolveAsync(db, id, releaseVersionId, cancellationToken);
        if (scope.IsFailure)
        {
            return ApiProblems.FromError(scope.Error!);
        }

        if (planType is null && planVersion is null && releaseVersionId is null)
        {
            // The current plan (FR-30, FR-40): the newest locked plan of either type, as the execution runner sees it.
            var currentId = await ExecutionQueries.CurrentPlanIdAsync(db, id, cancellationToken);
            var current = currentId is { } cid ? await db.Artifacts.Sdlc().AsNoTracking().FirstAsync(a => a.Id == cid, cancellationToken) : null;
            return current is null
                ? TypedResults.Ok(new ExecutionStepsDto(null, []))
                : TypedResults.Ok(await StepsAsync(db, scheduler, id, current, cancellationToken));
        }

        var type = planType is null ? SdlcArtifacts.ImplementationPlan : SdlcArtifacts.Parse(planType);
        if (type is not (SdlcArtifacts.ImplementationPlan or SdlcArtifacts.OptimizationPlan))
        {
            return ApiProblems.Validation(new Dictionary<string, string[]> { ["planType"] = ["Steps belong to implementation_plan or optimization_plan versions."] });
        }

        // A plan version number names one plan (numbers are per project); without one, the latest locked plan of the release
        // version (§6 Notes: default the version in development, else the latest released).
        var versionId = scope.Value;
        var plans = db.Artifacts.Sdlc().AsNoTracking().Where(a => a.ProjectId == id && a.Type == type && (planVersion != null || a.ReleaseVersionId == versionId));
        var plan = planVersion is { } version
            ? await plans.FirstOrDefaultAsync(a => a.Version == version, cancellationToken)
            : await plans.Where(a => a.Status == ArtifactStatus.Locked).OrderByDescending(a => a.Version).FirstOrDefaultAsync(cancellationToken);
        if (plan is null)
        {
            return planVersion is null
                ? TypedResults.Ok(new ExecutionStepsDto(null, []))
                : ApiProblems.NotFound($"Version {planVersion} of the {type} was not found.");
        }

        return TypedResults.Ok(await StepsAsync(db, scheduler, id, plan, cancellationToken));
    }

    /// <summary>FR-57: members; <see cref="ExecutionRunReader"/> reads and derives the runs.</summary>
    private static async Task<Results<Ok<IReadOnlyList<ExecutionRunDto>>, ProblemHttpResult, StatusCodeHttpResult>> ListExecutionRuns(
        Guid id,
        IProjectAccess access,
        TevrinDbContext db,
        ExecutionRunReader runs,
        CancellationToken cancellationToken,
        Guid? releaseVersionId = null)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var scope = await ReleaseVersionScope.ResolveAsync(db, id, releaseVersionId, cancellationToken);
        return scope.IsFailure ? ApiProblems.FromError(scope.Error!) : TypedResults.Ok(await runs.ListAsync(id, scope.Value, cancellationToken));
    }

    /// <summary>FR-57, D-V2-14: members; the step must belong to the project.</summary>
    private static async Task<Results<Ok<IReadOnlyList<StepAttemptDto>>, ProblemHttpResult, StatusCodeHttpResult>> ListStepAttempts(
        Guid id,
        Guid stepId,
        IProjectAccess access,
        TevrinDbContext db,
        ExecutionRunReader runs,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        return await db.ExecutionSteps.AsNoTracking().AnyAsync(s => s.Id == stepId && s.ProjectId == id, cancellationToken)
            ? TypedResults.Ok(await runs.AttemptsAsync(stepId, cancellationToken))
            : ApiProblems.NotFound("The execution step was not found.");
    }

    private static async Task<ExecutionStepsDto> StepsAsync(TevrinDbContext db, StepScheduler scheduler, Guid id, Artifact plan, CancellationToken cancellationToken)
    {
        var steps = await db.ExecutionSteps.AsNoTracking()
            .Where(s => s.ProjectId == id && s.PlanArtifactId == plan.Id)
            .OrderBy(s => s.StepNumber)
            .ToListAsync(cancellationToken);
        var git = await db.ProjectGitSettings.AsNoTracking()
            .Where(g => g.ProjectId == id)
            .Select(g => new { g.Provider, RepoUrl = g.Provider == GitProvider.GithubApp ? "https://github.com/" + g.RepoFullName : g.RepoUrl })
            .FirstOrDefaultAsync(cancellationToken);
        var attempts = await ExecutionQueries.BuildCheckAttemptsAsync(db, steps, cancellationToken);
        var waits = await scheduler.WaitsAsync(id, plan.Id, cancellationToken);
        List<int> running = [.. steps.Where(s => s.Status == StepStatus.InProgress).Select(s => s.StepNumber)];
        return new ExecutionStepsDto(
            new ExecutionPlanDto(plan.Id, plan.Type, plan.Version, plan.Status),
            [.. steps.Select(s => ToDto(s, git is null ? null : ExecutionQueries.CommitUrl(git.Provider, git.RepoUrl, s.CommitSha), attempts) with { Waits = StepWaitDto.Of(waits.GetValueOrDefault(s.Id)) })])
        {
            CurrentStepNumber = running.Count == 0 ? null : running[0],
            RunningStepNumbers = running,
        };
    }

    private static RouteHandlerBuilder WithExecutionControlResponses(this RouteHandlerBuilder builder, string conflicts) => builder
        .Produces<ExecutionStateDto>(StatusCodes.Status202Accepted)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict)
        .WithResponseDescriptions(
            (StatusCodes.Status403Forbidden, "FORBIDDEN: Viewers can't control execution."),
            (StatusCodes.Status404NotFound, "NOT_FOUND: the project."),
            (StatusCodes.Status409Conflict, conflicts));

    private static Task<Results<Accepted<ExecutionStateDto>, ProblemHttpResult, StatusCodeHttpResult>> StartExecution(
        Guid id, IProjectAccess access, ICurrentUser currentUser, ExecutionService execution, Infrastructure.Agents.IBuildLlmStartCheck llm, CancellationToken cancellationToken) =>
        ControlAsync(id, access, (actor, ct) => CheckedAsync(llm, id, () => execution.StartAsync(id, actor, ct), ct), currentUser, cancellationToken);

    /// <summary>FR-610: <paramref name="start"/> once the code generator and the code reviewer (and build fixer) can run.</summary>
    private static async Task<Result<ExecutionStateDto>> CheckedAsync(
        Infrastructure.Agents.IBuildLlmStartCheck llm, Guid id, Func<Task<Result<ExecutionStateDto>>> start, CancellationToken cancellationToken) =>
        await llm.CheckBuildAsync(id, [Domain.Sdlc.SdlcAgents.CodeGenerator, Domain.Sdlc.SdlcAgents.CodeReview], cancellationToken) is { } refused
            ? Result.Failure<ExecutionStateDto>(refused)
            : await start();

    private static Task<Results<Accepted<ExecutionStateDto>, ProblemHttpResult, StatusCodeHttpResult>> PauseExecution(
        Guid id, IProjectAccess access, ICurrentUser currentUser, ExecutionService execution, CancellationToken cancellationToken) =>
        ControlAsync(id, access, (actor, ct) => execution.PauseAsync(id, actor, ct), currentUser, cancellationToken);

    private static Task<Results<Accepted<ExecutionStateDto>, ProblemHttpResult, StatusCodeHttpResult>> ResumeExecution(
        Guid id, IProjectAccess access, ICurrentUser currentUser, ExecutionService execution, Infrastructure.Agents.IBuildLlmStartCheck llm, CancellationToken cancellationToken) =>
        ControlAsync(id, access, (actor, ct) => CheckedAsync(llm, id, () => execution.ResumeAsync(id, actor, ct), ct), currentUser, cancellationToken);

    /// <summary>Writers only (§2 ControlExecution); the service decides and writes; 202 with the runner's state.</summary>
    private static async Task<Results<Accepted<ExecutionStateDto>, ProblemHttpResult, StatusCodeHttpResult>> ControlAsync(
        Guid id,
        IProjectAccess access,
        Func<string, CancellationToken, Task<Result<ExecutionStateDto>>> action,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.ControlExecution, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var result = await action(currentUser.Actor, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Accepted($"/api/projects/{id}/execution/steps", result.Value)
            : ApiProblems.FromError(result.Error!);
    }

    private static ExecutionStepDto ToDto(ExecutionStep s, string? commitUrl, IReadOnlyDictionary<Guid, int> buildCheckAttempts) => new(
        s.Id,
        s.StepNumber,
        s.Title,
        s.Task,
        [.. s.DeclaredFiles.Select(f => new DeclaredFileDto(f.Path, f.Action, PathRules.IsProtected(f.Path)))],
        s.Dependencies,
        s.UserInstructions,
        s.Status,
        s.Attempt,
        s.Violations is null ? null : [.. s.Violations.Select(v => new StepViolationDto(v.Check, v.Code, v.Severity, v.Message, v.Path))],
        s.BranchName,
        s.CommitSha,
        s.StartedAt,
        s.CompletedAt,
        s.FileManifest is null ? null : [.. s.FileManifest.Select(FileManifestEntryDto.Of)],
        commitUrl,
        s.Origin,
        s.BuildCheckId is { } checkId && buildCheckAttempts.TryGetValue(checkId, out var attempt) ? attempt : null,
        s.BuildCheckId)
    {
        Continuations = s.Continuations,
        JoinFailures = s.JoinFailures,
        Sections = s.Sections,
        Read = s.Reads,
        Shared = s.Shared,
    };
}
