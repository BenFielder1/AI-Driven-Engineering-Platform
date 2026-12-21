using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-455, FR-457 (1.0.0 M91), §6: a user pack's secrets and the tool test. Viewers list the secrets (names, descriptions,
/// whether a value is set; never a value, and the last 4 characters only for Owners). Setting, describing or removing one
/// needs an Owner in a browser session (an API token is 403). <c>POST …/tools/{key}/test</c> (Contributor+) runs one call
/// under §4.107's rules: 400 <c>TOOL_CALL_BLOCKED</c> when the address isn't allowed, 409 <c>SECRET_REQUIRED</c> when a
/// secret has no value or isn't confirmed for the host (§4.122), 400 <c>VALIDATION</c> for arguments
/// that don't fit the input schema (or an unconfirmed destructive test), 429 <c>RATE_LIMITED</c> past 10 tests a minute per
/// user. Every test and every secret change is audited, without values.
/// </summary>
public static class UserPackToolEndpoints
{
    internal static void MapSecretsAndTests(RouteGroupBuilder group)
    {
        group.MapGet("/secrets", ListSecretsAsync)
            .WithName("ListPackSecrets")
            .WithSummary("FR-455: the pack's secrets and the secrets its tools name, without values (Viewer+; last4 for Owners only).")
            .Produces<IReadOnlyList<PackSecretDto>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        UserPackEndpoints.Describe<PackSecretDto>(
            group.MapPut("/secrets/{name}", (Guid id, string name, SetPackSecretRequest request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                    UserPackEndpoints.Run(access, id, ProjectAction.ChangeSettings, () => editor.EditAsync(id, "secret", name, "updated", () => editor.SetSecretAsync(id, name, request, ct), ct), ct))
                .RequireAuthorization(AuthConstants.BrowserSessionPolicy),
            "SetPackSecret",
            "FR-455: set or replace a secret's value (Owner, browser session); the value is never returned. 409 LIMIT_EXCEEDED past 20 secrets.");

        UserPackEndpoints.Describe<PackSecretDto>(
            group.MapPatch("/secrets/{name}", (Guid id, string name, UpdatePackSecretRequest request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                    UserPackEndpoints.Run(access, id, ProjectAction.ChangeSettings, () => editor.EditAsync(id, "secret", name, "updated", () => editor.UpdateSecretAsync(id, name, request, ct), ct), ct))
                .RequireAuthorization(AuthConstants.BrowserSessionPolicy),
            "UpdatePackSecret",
            "FR-455, FR-522, §4.122: describe a secret, say who provides it (publisher, either or consumer; part of the snapshot, so it takes effect in the next published version) and replace the hosts its value may be sent to (confirmedHosts) (Owner, browser session). 409 CONFLICT when a data source's base names the secret and it isn't publisher.");

        group.MapDelete("/secrets/{name}", DeleteSecretAsync)
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .WithName("DeletePackSecret")
            .WithSummary("FR-455: remove a secret and its value (Owner, browser session). Tools naming it keep the name, with no value.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        UserPackEndpoints.Describe<PackToolTestResultDto>(
            group.MapPost("/tools/{key}/test", (Guid id, string key, TestPackToolRequest request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                    UserPackEndpoints.Run(access, id, ProjectAction.RunAgents, () => editor.TestToolAsync(id, key, request, ct), ct))
                .RequireRateLimiting(AuthConstants.ToolTestRateLimit)
                .ProducesProblem(StatusCodes.Status429TooManyRequests),
            "TestPackTool",
            "FR-457: one call with sample arguments under §4.107 (Contributor+): status, duration and the first 4,000 characters, redacted. "
            + "400 TOOL_CALL_BLOCKED; 409 SECRET_REQUIRED (a secret with no value, or not confirmed for the host); 400 VALIDATION (arguments, or an unconfirmed destructive tool); 429 RATE_LIMITED past 10 a minute.");
    }

    private static async Task<Results<Ok<IReadOnlyList<PackSecretDto>>, ProblemHttpResult>> ListSecretsAsync(
        Guid id, IProjectAccess access, UserPackEditor editor, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var owner = grant.Value.SystemRole == SystemRole.Admin || grant.Value.ProjectRole == ProjectRole.Owner;
        var secrets = await editor.ListSecretsAsync(id, owner, cancellationToken);
        return secrets.IsFailure ? ApiProblems.FromError(secrets.Error!) : TypedResults.Ok(secrets.Value);
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteSecretAsync(
        Guid id, string name, IProjectAccess access, UserPackEditor editor, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.ChangeSettings, cancellationToken);
        var deleted = grant.IsFailure ? Result.Failure(grant.Error!) : await editor.EditAsync(id, "secret", name, "deleted", () => editor.DeleteSecretAsync(id, name, cancellationToken), cancellationToken);
        if (deleted.IsSuccess)
        {
            return TypedResults.NoContent();
        }

        return deleted.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(deleted.Error) : ApiProblems.FromError(deleted.Error);
    }
}
