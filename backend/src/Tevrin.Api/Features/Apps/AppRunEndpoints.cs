using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Platform.Access;
using Tevrin.Platform.Apps;
using Tevrin.Platform.Domain.Runs;
using Tevrin.Platform.Runs;

namespace Tevrin.Api.Features.Apps;

/// <summary>FR-497: an app's LLM binding: provider, model and the owner's connection (its label and last 4 characters,
/// never its key); <c>usable</c> is whether app runs can start with it, <c>problem</c> why not.</summary>
public sealed record AppLlmBindingDto(
    LlmProvider? Provider, string? Model, Guid? CredentialId, string? CredentialLabel, string? CredentialLast4, bool Usable, string? Problem);

/// <summary>FR-497: set the binding. Anthropic and OpenAI need one of your connections for that provider
/// (<c>credentialId</c>); Ollama and Fake take none.</summary>
public sealed record SetAppLlmBindingRequest(LlmProvider? Provider, string? Model, Guid? CredentialId);

/// <summary>FR-500: one of the app's runs: the workflow (slug), its public pipeline id, the pinned version, the subject and
/// the workspace (project) it runs in.</summary>
public sealed record AppRunDto(
    Guid Id,
    Guid WorkspaceId,
    Guid ProjectId,
    string Workflow,
    string Pipeline,
    string? Version,
    string Subject,
    GenericRunStatus Status,
    string PackStatus,
    string CurrentStage,
    int Checkpoint,
    ApprovalMode ApprovalMode,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt);

/// <summary>FR-500: a page of the app's runs, newest first.</summary>
public sealed record AppRunListDto(IReadOnlyList<AppRunDto> Items, string? NextCursor);

/// <summary>FR-500, §4.112: one of the app's workspaces (the project for a workflow and subject), with its run count.</summary>
public sealed record AppWorkspaceDto(Guid Id, Guid PackId, string Workflow, string Subject, Guid ProjectId, string ProjectName, int Runs, DateTimeOffset CreatedAt);

/// <summary>
/// FR-497, FR-500 (1.0.0, M103), §6 <c>/api/apps/{appId}/llm</c>, <c>/runs</c>, <c>/workspaces[/{id}]</c>: an app's LLM
/// binding, its runs across workflows and its workspaces, for its owner (anyone else gets 404). In each workspace the owner
/// is the project's Owner, so the run pages (<c>/api/pipeline-runs/{runId}/…</c>) work as for any project.
/// </summary>
public static class AppRunEndpoints
{
    public static IEndpointRouteBuilder MapAppRunEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(DeveloperAppEndpoints.Route + "/{appId:guid}")
            .WithTags("Apps")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/llm", GetAppLlmBinding)
            .WithName("GetAppLlmBinding")
            .WithSummary("FR-497, §4.115: the app's LLM binding and whether app runs can start with it (owner).");

        group.MapPut("/llm", SetAppLlmBinding)
            .WithName("SetAppLlmBinding")
            .WithSummary("FR-497: set the app's provider, model and (Anthropic, OpenAI) one of your own connections for that provider; app runs use only it, never the publisher's or a system key. All three null clears the binding (200; app runs then stop with PROVIDER_NOT_CONFIGURED). "
                + "400 VALIDATION; 400 LLM_PROVIDER_UNAVAILABLE for a provider this server turned off (FR-157); 403 CREDENTIAL_NOT_OWNER for someone else's connection; 409 CONFLICT for a concurrent edit (owner).")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/runs", ListAppRuns)
            .WithName("ListAppRuns")
            .WithSummary("FR-500: the app's runs across its workflows, newest first; filters workflow (slug), version, subject, status (wire value), from and to (startedAt); cursor paging (limit 1–200, default 50) (owner).")
            .ProducesValidationProblem();

        group.MapGet("/workspaces", ListAppWorkspaces)
            .WithName("ListAppWorkspaces")
            .WithSummary("FR-500, §4.112: the app's workspaces (one per workflow and subject), newest first, with their run counts (owner).");

        group.MapGet("/workspaces/{workspaceId:guid}", GetAppWorkspace)
            .WithName("GetAppWorkspace")
            .WithSummary("FR-500: one of the app's workspaces (owner).");

        group.MapDelete("/workspaces/{workspaceId:guid}", DeleteAppWorkspace)
            .WithName("DeleteAppWorkspace")
            .WithSummary("FR-500, §4.112: delete a workspace with its project and all its runs (owner). The app's next run for that subject starts a new one.")
            .Produces(StatusCodes.Status204NoContent);

        return app;
    }

    private static async Task<Results<Ok<AppLlmBindingDto>, ProblemHttpResult>> GetAppLlmBinding(
        Guid appId, ICurrentUser currentUser, AppAccess access, AppLlmBindings bindings, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        return app is null ? NotFound() : TypedResults.Ok(ToDto(await bindings.GetAsync(app, cancellationToken)));
    }

    private static async Task<Results<Ok<AppLlmBindingDto>, ValidationProblem, ProblemHttpResult>> SetAppLlmBinding(
        Guid appId, SetAppLlmBindingRequest request, ICurrentUser currentUser, AppAccess access, AppLlmBindings bindings, CancellationToken cancellationToken)
    {
        var app = await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        try
        {
            var set = await bindings.SetAsync(app, request.Provider, request.Model, request.CredentialId, currentUser.Actor, cancellationToken);
            return set.IsSuccess ? TypedResults.Ok(ToDto(set.Value))
                : set.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(set.Error)
                : ApiProblems.FromError(set.Error);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Of(ErrorCodes.Conflict, "The app was changed since you loaded it. Reload and try again.");
        }
    }

    private static async Task<Results<Ok<AppRunListDto>, ValidationProblem, ProblemHttpResult>> ListAppRuns(
        Guid appId,
        [FromQuery] string? workflow,
        [FromQuery] string? version,
        [FromQuery] string? subject,
        [FromQuery] string? status,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] string? cursor,
        [FromQuery] int? limit,
        ICurrentUser currentUser,
        AppAccess access,
        AppRunQueries queries,
        Tevrin.Infrastructure.Persistence.TevrinDbContext db,
        CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return NotFound();
        }

        GenericRunStatus? wanted = null;
        if (status is not null)
        {
            if (!EnumStrings.TryParse<GenericRunStatus>(status, out var parsed))
            {
                return Invalid("status", $"status must be one of: {string.Join(", ", EnumStrings.Values<GenericRunStatus>())}.");
            }

            wanted = parsed;
        }

        if (subject is not null && !AppRunRules.IsValidSubject(subject))
        {
            return Invalid("subject", "subject must be 1–128 characters of letters, digits and . _ : @ -");
        }

        var size = limit ?? AppRunQueries.DefaultPageSize;
        if (size is < 1 or > AppRunQueries.MaxPageSize)
        {
            return Invalid("limit", $"limit must be between 1 and {AppRunQueries.MaxPageSize}.");
        }

        Guid? after = null;
        if (cursor is not null)
        {
            if (!Guid.TryParse(cursor, out var id))
            {
                return Invalid("cursor", "cursor must be a nextCursor value from a previous page.");
            }

            after = id;
        }

        Guid? packId = null;
        if (workflow is not null)
        {
            packId = await db.Packs.AsNoTracking().Where(p => p.Slug == workflow).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(cancellationToken);
            if (packId is null)
            {
                return TypedResults.Ok(new AppRunListDto([], null));
            }
        }

        var page = await queries.ListAsync(
            appId, new AppRunFilter { PackId = packId, Version = version, Subject = subject, Status = wanted, From = from, To = to }, after, size, cancellationToken);
        return TypedResults.Ok(new AppRunListDto([.. page.Items.Select(ToDto)], page.NextCursor));
    }

    private static async Task<Results<Ok<List<AppWorkspaceDto>>, ProblemHttpResult>> ListAppWorkspaces(
        Guid appId, ICurrentUser currentUser, AppAccess access, AppRunQueries queries, CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return NotFound();
        }

        return TypedResults.Ok((await queries.WorkspacesAsync(appId, null, cancellationToken)).Select(ToDto).ToList());
    }

    private static async Task<Results<Ok<AppWorkspaceDto>, ProblemHttpResult>> GetAppWorkspace(
        Guid appId, Guid workspaceId, ICurrentUser currentUser, AppAccess access, AppRunQueries queries, CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return NotFound();
        }

        return (await queries.WorkspacesAsync(appId, workspaceId, cancellationToken)) is [var workspace]
            ? TypedResults.Ok(ToDto(workspace))
            : ApiProblems.NotFound("The workspace was not found.");
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAppWorkspace(
        Guid appId, Guid workspaceId, ICurrentUser currentUser, AppAccess access, AppWorkspaces workspaces, CancellationToken cancellationToken)
    {
        if (await access.OwnedAppAsync(appId, currentUser.RequiredUserId, cancellationToken) is null)
        {
            return NotFound();
        }

        return await workspaces.DeleteAsync(appId, workspaceId, currentUser.Actor, cancellationToken)
            ? TypedResults.NoContent()
            : ApiProblems.NotFound("The workspace was not found.");
    }

    private static ValidationProblem Invalid(string field, string message) =>
        ApiProblems.Validation(new DomainError(ErrorCodes.Validation, message) { Field = field });

    private static ProblemHttpResult NotFound() => ApiProblems.NotFound("The app was not found.");

    private static AppLlmBindingDto ToDto(AppLlmBindingView b) =>
        new(b.Provider, b.Model, b.CredentialId, b.CredentialLabel, b.CredentialLast4, b.Usable, b.Problem);

    private static AppRunDto ToDto(AppRunView r) =>
        new(r.Id, r.WorkspaceId, r.ProjectId, r.Slug, r.PipelineId, r.Version, r.Subject, r.Status, r.PackStatus, r.CurrentStage, r.Checkpoint, r.ApprovalMode, r.StartedAt, r.CompletedAt);

    private static AppWorkspaceDto ToDto(AppWorkspaceView w) => new(w.Id, w.PackId, w.Slug, w.Subject, w.ProjectId, w.ProjectName, w.Runs, w.CreatedAt);
}
