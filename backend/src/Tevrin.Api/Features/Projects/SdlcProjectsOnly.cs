using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-442 (1.0.0): engine and app projects have no Git, Stack or Deployment settings. The project endpoints of those
/// sections (<c>/api/projects/{id}/git</c>, <c>/stack</c>, <c>/settings/git…</c>, <c>/settings/deployment…</c>,
/// <c>/deployments</c>, <c>/migrations</c>), and the SDLC lifecycle's (<c>/refinement</c>, <c>/phase</c>, <c>/analysis</c>,
/// <c>/execution</c>, <c>/artifacts</c>, <c>/gates</c>, <c>/runs</c>, <c>/versions</c>, <c>/checkpoints</c>, <c>/review</c>,
/// <c>/compliance…</c>, <c>/release…</c>, <c>/rollback…</c>, <c>/sources</c>) answer 409 <c>PROJECT_KIND_MISMATCH</c> for
/// them. Members, settings (General, LLM, Notifications), activity, pipelines, pipeline runs and triggers stay open. A caller who can't see the
/// project still gets the 404 (or 401) of the project's permissions, so the check reveals nothing; an unknown project
/// reaches the handler, which answers as before.
/// </summary>
internal static class SdlcProjectsOnly
{
    public const string MismatchTitle = "This is an SDLC feature; engine projects don't have it.";

    /// <summary>Adds the check to an endpoint or a route group whose routes carry the project id as <c>{id}</c>.</summary>
    public static TBuilder ForSdlcProjectsOnly<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status409Conflict, typeof(ProblemDetails), ["application/problem+json"]));
        return builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.GetRouteValue("id") is not string raw || !Guid.TryParse(raw, out var projectId))
            {
                return await next(context);
            }

            var db = http.RequestServices.GetRequiredService<TevrinDbContext>();
            var kind = await db.Projects.AsNoTracking()
                .Where(p => p.Id == projectId)
                .Select(p => (ProjectKind?)p.Kind)
                .FirstOrDefaultAsync(http.RequestAborted);
            if (kind is null or ProjectKind.Sdlc)
            {
                return await next(context);
            }

            var grant = await http.RequestServices.GetRequiredService<IProjectAccess>().CheckAsync(projectId, ProjectAction.View, http.RequestAborted);
            return grant.IsFailure
                ? ApiProblems.FromError(grant.Error!)
                : ApiProblems.FromError(new DomainError(ErrorCodes.ProjectKindMismatch, MismatchTitle));
        });
    }
}
