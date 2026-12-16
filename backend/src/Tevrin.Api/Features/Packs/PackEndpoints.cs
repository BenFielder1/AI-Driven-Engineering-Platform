using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Packs;

/// <summary>FR-441, FR-451: a pipeline of a pack, as Start run and the pack page offer it.</summary>
public sealed record PackPipelineDto(string Id, string Title);

/// <summary>
/// FR-441, FR-451: a pack a new engine project can be bound to. <c>slug</c> is the id <c>POST /api/engine-projects</c>
/// takes as <c>source.packId</c> (e.g. <c>coach</c>); <c>pipelines</c> are the pipelines the pack registers.
/// </summary>
public sealed record PackSummaryDto(Guid Id, string Slug, string Title, IReadOnlyList<PackPipelineDto> Pipelines);

/// <summary>
/// FR-441, FR-451 (1.0.0): the pack catalogue (§7 <c>/engine/new</c> and the pack page). <c>kind=official</c> (the default)
/// lists the official packs from the <c>packs</c> table with the pipelines the engine registered for each (never the SDLC
/// pipeline, which runs only on SDLC projects). <c>kind=user</c> lists nothing until user packs land (PR 3).
/// </summary>
public static class PackEndpoints
{
    public static IEndpointRouteBuilder MapPackEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/packs", ListPacks)
            .WithTags("Engine projects")
            .RequireAuthorization()
            .WithName("ListPacks")
            .WithSummary("FR-441, FR-451: the packs an engine project can be bound to (any signed-in user). kind=official (default) lists the official packs, ordered by title, each with the pipelines it registers (id and title; never the SDLC pipeline); slug is the packId POST /api/engine-projects takes. kind=user lists nothing until user packs (PR 3). 400 VALIDATION for an unknown kind.")
            .Produces<IReadOnlyList<PackSummaryDto>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        return app;
    }

    private static async Task<Ok<IReadOnlyList<PackSummaryDto>>> ListPacks(
        TevrinDbContext db,
        PipelineDefinitionResolver definitions,
        CancellationToken cancellationToken,
        [WireEnum(typeof(PackKind))] string? kind = null)
    {
        // PR 2: only official packs exist; a user's own packs come with the pack builder (PR 3).
        if (kind is not null && EnumStrings.Parse<PackKind>(kind) == PackKind.User)
        {
            return TypedResults.Ok<IReadOnlyList<PackSummaryDto>>([]);
        }

        var rows = await db.Packs.AsNoTracking()
            .Where(p => p.Kind == PackKind.Official && p.Slug != null)
            .Select(p => new PackCatalogRow(p.Id, p.Slug!, p.Title))
            .ToListAsync(cancellationToken);
        var pipelines = definitions.Registered()
            .Select(d => new RegisteredPipeline(d.PackId, d.Definition!.Pipeline, d.Definition.Title));
        var catalog = OfficialPackCatalog.Build(rows, pipelines, SdlcPack.PackId);
        return TypedResults.Ok<IReadOnlyList<PackSummaryDto>>([.. catalog.Select(p =>
            new PackSummaryDto(p.Id, p.Slug, p.Title, [.. p.Pipelines.Select(x => new PackPipelineDto(x.PipelineId, x.Title))]))]);
    }
}
