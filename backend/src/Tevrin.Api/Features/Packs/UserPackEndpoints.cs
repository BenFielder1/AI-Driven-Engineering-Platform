using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-452–FR-459 (1.0.0, M89): an engine project's own user pack and its components (§6). Viewers read; Contributors and
/// above write (<see cref="ProjectAction.CreateDraft"/>). Writes send the row's <c>version</c> (409 <c>CONFLICT</c> when
/// stale); a full pack is 409 <c>LIMIT_EXCEEDED</c>; a bad key 400 <c>VALIDATION</c>; a project without a user pack of its
/// own 409 <c>PROJECT_KIND_MISMATCH</c>. FR-624 (1.1.0): a project on an official pack has every one of them: reads show
/// the official content, and each write goes through <see cref="UserPackEditor.EditAsync{T}"/>, so the first one makes the
/// project copy; <c>…/discard-changes</c> follows the official pack again. FR-626: <c>…/summary</c> is the Pack page. Import and export (FR-462, M90) are in <see cref="UserPackTransferEndpoints"/>;
/// secrets and the tool test (FR-455, FR-457, M91) in <see cref="UserPackToolEndpoints"/>; the rule tester and the rule
/// catalogue (FR-514, FR-520, M94) in <see cref="UserPackRuleEndpoints"/>.
/// </summary>
public static class UserPackEndpoints
{
    internal const string Route = "/api/engine-projects/{id:guid}/pack";

    public static IEndpointRouteBuilder MapUserPackEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Route).WithTags("User packs").RequireAuthorization();

        Describe<UserPackDto>(group.MapGet("", (Guid id, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                Run(access, id, ProjectAction.View, () => editor.GetPackAsync(id, ct), ct)),
            "GetUserPack", "FR-452: the project's own user pack with its component counts (Viewer+).");
        Describe<UserPackDto>(group.MapPatch("", (Guid id, UpdateUserPackRequest request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                Run(access, id, ProjectAction.CreateDraft, () => editor.EditAsync(id, "pack", null, "updated", () => editor.UpdatePackAsync(id, request, ct), ct), ct)),
            "UpdateUserPack", "FR-452: rename the pack (Contributor+); send its version. FR-624: on a project following an official pack it makes the project copy.");
        Describe<PackPageDto>(group.MapGet("/summary", (Guid id, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                Run(access, id, ProjectAction.View, () => editor.SummaryAsync(id, ct), ct)),
            "GetPackSummary",
            "FR-626: the Pack page for any pack (its own, an official pack it follows, or its copy of one), from its current content: purpose, pipelines with their graphs, agents as role cards, gates, inputs, artefacts, rules in words, tools and hosts, secrets, built-ins as locked parts, the copy banner and, for a draft, what is missing (Viewer+).");
        Describe<PackPageDto>(group.MapPost("/discard-changes", (Guid id, DiscardPackChangesRequest request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                Run(access, id, ProjectAction.ChangeSettings, () => editor.DiscardChangesAsync(id, request, ct), ct))
                .RequireAuthorization(AuthConstants.BrowserSessionPolicy),
            "DiscardPackChanges",
            "FR-624: removes a project copy's changes, its secrets and their values; the project follows its official pack again (Owner, browser session, as the secret routes). Send the copy's version (409 CONFLICT when stale); 409 PROJECT_KIND_MISMATCH when the project isn't on a copy. Answers the summary.");

        MapComponent<PackAgentDto, CreatePackAgentRequest, UpdatePackAgentRequest>(
            group, "agents", "agent", "PackAgent", "PackAgents", "FR-453: agents; a changed prompt raises promptVersion by one",
            (e, id, ct) => e.ListAgentsAsync(id, ct), (e, id, k, ct) => e.GetAgentAsync(id, k, ct), (e, id, r, ct) => e.CreateAgentAsync(id, r, ct),
            (e, id, k, r, ct) => e.UpdateAgentAsync(id, k, r, ct), (e, id, k, v, ct) => e.DeleteAgentAsync(id, k, v, ct), d => d.Key);
        MapComponent<PackArtifactTemplateDto, CreatePackArtifactTemplateRequest, UpdatePackArtifactTemplateRequest>(
            group, "artifacts", "artifact", "PackArtifactTemplate", "PackArtifactTemplates", "FR-454: artefact templates; a json template's schema must be valid JSON Schema (draft 2020-12)",
            (e, id, ct) => e.ListArtifactsAsync(id, ct), (e, id, k, ct) => e.GetArtifactAsync(id, k, ct), (e, id, r, ct) => e.CreateArtifactAsync(id, r, ct),
            (e, id, k, r, ct) => e.UpdateArtifactAsync(id, k, r, ct), (e, id, k, v, ct) => e.DeleteArtifactAsync(id, k, v, ct), d => d.Key);
        MapComponent<PackToolDto, CreatePackToolRequest, UpdatePackToolRequest>(
            group, "tools", "tool", "PackTool", "PackTools", "FR-455: HTTP tools (§4.107); headers name pack secrets as {{secret.NAME}}, never their values",
            (e, id, ct) => e.ListToolsAsync(id, ct), (e, id, k, ct) => e.GetToolAsync(id, k, ct), (e, id, r, ct) => e.CreateToolAsync(id, r, ct),
            (e, id, k, r, ct) => e.UpdateToolAsync(id, k, r, ct), (e, id, k, v, ct) => e.DeleteToolAsync(id, k, v, ct), d => d.Key);
        MapComponent<PackRuleDto, CreatePackRuleRequest, UpdatePackRuleRequest>(
            group, "rules", "rule", "PackRule", "PackRules", "FR-513: rules (check rules until M95); a definition problem is 400 VALIDATION under its field as 'CODE (at n): message', a failing example is saved and listed in diagnostics (RULE_EXAMPLE_FAILED)",
            (e, id, ct) => e.ListRulesAsync(id, ct), (e, id, k, ct) => e.GetRuleAsync(id, k, ct), (e, id, r, ct) => e.CreateRuleAsync(id, r, ct),
            (e, id, k, r, ct) => e.UpdateRuleAsync(id, k, r, ct), (e, id, k, v, ct) => e.DeleteRuleAsync(id, k, v, ct), d => d.Key,
            writes: w => w.WithMetadata(new RequestSizeLimitAttribute(UserPackRuleEndpoints.MaxRuleRequestBytes)));
        MapComponent<PackFlowDto, CreatePackFlowRequest, UpdatePackFlowRequest>(
            group, "flows", "flow", "PackFlow", "PackFlows", "FR-458: communication flows; config is a JSON object",
            (e, id, ct) => e.ListFlowsAsync(id, ct), (e, id, k, ct) => e.GetFlowAsync(id, k, ct), (e, id, r, ct) => e.CreateFlowAsync(id, r, ct),
            (e, id, k, r, ct) => e.UpdateFlowAsync(id, k, r, ct), (e, id, k, v, ct) => e.DeleteFlowAsync(id, k, v, ct), d => d.Key);
        MapComponent<UserPackPipelineDto, CreatePackPipelineRequest, UpdatePackPipelineRequest>(
            group, "pipelines", "pipeline", "PackPipeline", "PackPipelines", "FR-459: pipelines; canvas mode with its document (§4.106), or yaml mode with its text",
            (e, id, ct) => e.ListPipelinesAsync(id, ct), (e, id, k, ct) => e.GetPipelineAsync(id, k, ct), (e, id, r, ct) => e.CreatePipelineAsync(id, r, ct),
            (e, id, k, r, ct) => e.UpdatePipelineAsync(id, k, r, ct), (e, id, k, v, ct) => e.DeletePipelineAsync(id, k, v, ct), d => d.Key,
            writes: w => w.WithMetadata(new RequestSizeLimitAttribute(MaxPipelineRequestBytes)));
        var validate = group.MapPost("/pipelines/{key}/validate",
                (Guid id, string key, ValidatePackPipelineRequest? request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                    Run(access, id, ProjectAction.View, () => editor.ValidatePipelineAsync(id, key, request, ct), ct))
            .WithMetadata(new RequestSizeLimitAttribute(MaxPipelineRequestBytes))
            .RequireRateLimiting(AuthConstants.PipelineValidateRateLimit);
        Describe<IReadOnlyList<PipelineDiagnosticDto>>(validate,
            "ValidatePackPipeline",
            "FR-460: compiles the pipeline (or the unsaved canvas or yaml in the body) and lists its diagnostics; empty when it can run (Viewer+). A canvas or YAML over 500 KB is a DEF_USER_PACK_LIMIT diagnostic; 429 RATE_LIMITED past the per-user rate.");
        validate.ProducesProblem(StatusCodes.Status429TooManyRequests);
        UserPackTransferEndpoints.MapTransfer(group); // FR-462 (M90)
        UserPackToolEndpoints.MapSecretsAndTests(group); // FR-455, FR-457 (M91)
        UserPackRuleEndpoints.MapRuleTest(group); // FR-514 (M94)
        PackPublishingEndpoints.MapPublishing(group); // FR-479–FR-481 (M101)
        PackInviteEndpoints.MapInvites(group); // FR-482 (M101)
        PackAccessEndpoints.MapAccess(group); // FR-487, FR-488 (M102)
        return app;
    }

    private static void MapComponent<TDto, TCreate, TUpdate>(
        RouteGroupBuilder group,
        string segment,
        string noun,
        string singular,
        string plural,
        string summary,
        Func<UserPackEditor, Guid, CancellationToken, Task<Result<IReadOnlyList<TDto>>>> list,
        Func<UserPackEditor, Guid, string, CancellationToken, Task<Result<TDto>>> get,
        Func<UserPackEditor, Guid, TCreate, CancellationToken, Task<Result<TDto>>> create,
        Func<UserPackEditor, Guid, string, TUpdate, CancellationToken, Task<Result<TDto>>> update,
        Func<UserPackEditor, Guid, string, uint?, CancellationToken, Task<Result>> delete,
        Func<TDto, string> keyOf,
        Action<RouteHandlerBuilder>? writes = null)
        where TCreate : notnull
        where TUpdate : notnull
    {
        Describe<IReadOnlyList<TDto>>(group.MapGet($"/{segment}", (Guid id, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                Run(access, id, ProjectAction.View, () => list(editor, id, ct), ct)),
            $"List{plural}", $"{summary}. Lists them in key order (Viewer+).");
        Describe<TDto>(group.MapGet($"/{segment}/{{key}}", (Guid id, string key, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                Run(access, id, ProjectAction.View, () => get(editor, id, key, ct), ct)),
            $"Get{singular}", $"{summary}. One by key (Viewer+).");
        group.MapPost($"/{segment}", async (Guid id, TCreate request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                {
                    var result = await Run(access, id, ProjectAction.CreateDraft, () => editor.EditAsync(id, noun, null, "created", () => create(editor, id, request, ct), ct), ct);
                    return result.Result is Ok<TDto> ok
                        ? (Results<Created<TDto>, ValidationProblem, ProblemHttpResult>)TypedResults.Created($"{Route.Replace("{id:guid}", id.ToString(), StringComparison.Ordinal)}/{segment}/{keyOf(ok.Value!)}", ok.Value)
                        : result.Result is ValidationProblem invalid ? invalid : (ProblemHttpResult)result.Result;
                })
            .WithName($"Create{singular}")
            .WithSummary($"{summary}. Adds one (Contributor+). 409 CONFLICT when the key is used, LIMIT_EXCEEDED when the pack is full.")
            .Add(writes)
            .Produces<TDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        Describe<TDto>(group.MapPut($"/{segment}/{{key}}", (Guid id, string key, TUpdate request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                Run(access, id, ProjectAction.CreateDraft, () => editor.EditAsync(id, noun, key, "updated", () => update(editor, id, key, request, ct), ct), ct)).Add(writes),
            $"Update{singular}", $"{summary}. Replaces one (Contributor+); send its version (409 CONFLICT when stale).");
        group.MapDelete($"/{segment}/{{key}}", async (Guid id, string key, uint? version, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                {
                    var grant = await access.CheckAsync(id, ProjectAction.CreateDraft, ct);
                    var deleted = grant.IsFailure ? Result.Failure(grant.Error!) : await editor.EditAsync(id, noun, key, "deleted", () => delete(editor, id, key, version, ct), ct);
                    return deleted.IsFailure
                        ? (Results<NoContent, ValidationProblem, ProblemHttpResult>)ApiProblems.FromError(deleted.Error!)
                        : TypedResults.NoContent();
                })
            .WithName($"Delete{singular}")
            .WithSummary($"{summary}. Deletes one (Contributor+); version is optional (409 CONFLICT when stale, or when a pipeline still uses it).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// M92 review: the largest pipeline create, update or validate body. A canvas document or YAML is at most 500 KB
    /// (§4.103); the rest allows for the JSON framing and string escaping of a 500 KB YAML. Over it, Kestrel refuses the
    /// body before it is read.
    /// </summary>
    public const long MaxPipelineRequestBytes = 1024 * 1024;

    private static RouteHandlerBuilder Add(this RouteHandlerBuilder builder, Action<RouteHandlerBuilder>? configure)
    {
        configure?.Invoke(builder);
        return builder;
    }

    internal static async Task<Results<Ok<T>, ValidationProblem, ProblemHttpResult>> Run<T>(
        IProjectAccess access, Guid id, ProjectAction action, Func<Task<Result<T>>> run, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, action, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var result = await run();
        if (result.IsSuccess)
        {
            return TypedResults.Ok(result.Value);
        }

        return result.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(result.Error) : ApiProblems.FromError(result.Error);
    }

    internal static void Describe<T>(RouteHandlerBuilder builder, string operationId, string summary) =>
        builder.WithName(operationId)
            .WithSummary(summary)
            .Produces<T>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
}
