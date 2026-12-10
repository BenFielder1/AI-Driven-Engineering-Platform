using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Tevrin.ConsumerApi.Errors;
using Tevrin.ConsumerApi.Security;
using Tevrin.Platform.Consumer;

namespace Tevrin.ConsumerApi.Workflows;

/// <summary>
/// FR-491 (1.0.0, M103): discovery. <c>GET /v1/workflows</c> lists the workflows the app has active access to (§4.111
/// checks 1 and 2 only); <c>GET /v1/workflows/{slug}</c> describes one version (checks 1, 2 and 4–6). The group's
/// <see cref="ConsumerAuthorizationFilter"/> has decided before a handler runs.
/// </summary>
public static class WorkflowEndpoints
{
    public static RouteGroupBuilder MapWorkflowEndpoints(this RouteGroupBuilder v1)
    {
        ArgumentNullException.ThrowIfNull(v1);
        var group = v1.MapGroup("/workflows").WithTags("Workflows");

        group.MapGet("/", ListWorkflows)
            .WithName("ListWorkflows")
            .WithSummary("FR-491: the workflows this app has active access to (an active grant, the pack not withdrawn, the listing still visible to the app's owner), in title order.")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/{slug}", GetWorkflow)
            .WithName("GetWorkflow")
            .Produces<WorkflowDto>()
            .WithSummary("FR-491: one version of a workflow (the latest published, or ?version=): per pipeline its id, triggers, approval modes, inputs with their JSON Schemas, gates and outputs; and the secrets this app may or must provide, with their hosts and whether it has set them (never a value). 404 NOT_FOUND for a workflow the app has never had access to, or a version that isn't published.")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return v1;
    }

    private static async Task<Ok<WorkflowListDto>> ListWorkflows(HttpContext http, ConsumerWorkflows workflows, CancellationToken cancellationToken)
    {
        var caller = http.Caller();
        var items = await workflows.ListAsync(caller.App, cancellationToken);
        return TypedResults.Ok(new WorkflowListDto([.. items.Select(w => w.ToDto())]));
    }

    private static async Task<IResult> GetWorkflow(
        string slug, [FromQuery] string? version, HttpContext http, ConsumerWorkflows workflows, CancellationToken cancellationToken)
    {
        var caller = http.Caller();
        if (caller.PackId is not { } packId)
        {
            return ConsumerProblems.Problem(Tevrin.Domain.Common.ErrorCodes.NotFound, "The workflow was not found.");
        }

        var detail = await workflows.DescribeAsync(caller.App, packId, version, cancellationToken);
        return detail.IsFailure ? ConsumerProblems.FromError(detail.Error!) : TypedResults.Ok(detail.Value.ToDto());
    }
}
