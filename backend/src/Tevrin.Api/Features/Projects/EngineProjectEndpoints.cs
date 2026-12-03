using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// FR-441 (1.0.0): engine projects (§6 <c>POST /api/engine-projects</c>). Any signed-in user may create one and becomes its
/// Owner. It has no idea, no repository and no SDLC run, and is bound to one pack. An engine project reuses the project
/// endpoints for General, Members, LLM, Notifications and Danger (FR-442), and is listed by <c>GET /api/projects?kind=engine</c>.
/// </summary>
public static class EngineProjectEndpoints
{
    public static IEndpointRouteBuilder MapEngineProjectEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/engine-projects", CreateEngineProject)
            .WithTags("Engine projects")
            .RequireAuthorization()
            .WithName("CreateEngineProject")
            .WithSummary("FR-441: create an engine project (any signed-in user; the caller becomes its Owner). source is { type: official, packId } (an official pack's id, e.g. coach); blank and import come with user packs (PR 3) and give 400 VALIDATION until then. No idea, repository or SDLC run is created. 400 VALIDATION; 404 NOT_FOUND for an unknown official pack.")
            .Produces<ProjectDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    private static async Task<Results<Created<ProjectDto>, ValidationProblem, ProblemHttpResult>> CreateEngineProject(
        CreateEngineProjectRequest request, ICurrentUser currentUser, EngineProjectCreator creator, CancellationToken cancellationToken)
    {
        var created = await creator.CreateAsync(request, currentUser.RequiredUserId, currentUser.Actor, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(created.Error!) : ApiProblems.FromError(created.Error!);
        }

        var (project, pack) = created.Value;
        return TypedResults.Created(
            $"/api/projects/{project.Id}",
            ProjectMapping.ToDto(project, ProjectRole.Owner, Stack.ProjectPresetRef.None, deploymentsEnabled: false, previewMigrationsEnabled: false, ProjectMapping.ToDto(pack)));
    }
}

/// <summary>FR-440: the pack an engine or app project runs, as the project DTOs show it.</summary>
internal static class ProjectPacks
{
    public static async Task<ProjectPackDto?> DtoAsync(TevrinDbContext db, Guid? packId, CancellationToken cancellationToken) =>
        packId is { } id
            ? await db.Packs.AsNoTracking().Where(p => p.Id == id).Select(p => new ProjectPackDto(p.Id, p.Kind, p.Slug, p.Title)).FirstOrDefaultAsync(cancellationToken)
            : null;
}

/// <summary>
/// FR-441: creates an engine project in one <c>SaveChanges</c>: the project (kind <c>engine</c>, bound to the official
/// pack), the creator's Owner membership, LLM settings (the §4.24 default for the creator, as a new SDLC project gets;
/// none when no provider is usable, so the project reads the server default), empty notification settings and the
/// <c>PROJECT_CREATED</c> event. No Git settings, release version, SDLC run or job.
/// </summary>
public sealed partial class EngineProjectCreator(TevrinDbContext db, ProjectCreator projects, TimeProvider time, ILogger<EngineProjectCreator> logger)
{
    public async Task<Result<(Project Project, PackRecord Pack)>> CreateAsync(
        CreateEngineProjectRequest request, Guid ownerId, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var validation = EngineProjectRules.ValidateNew(request.Name, request.Description, request.Source?.Type, request.Source?.PackId);
        if (validation.IsFailure)
        {
            return Result.Failure<(Project, PackRecord)>(validation.Error!);
        }

        // PR 2: official packs only (validated above). The slug is citext, so the id matches case-insensitively.
        var packId = request.Source!.PackId!.Trim();
        var pack = await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Kind == PackKind.Official && p.Slug == packId, cancellationToken);
        if (pack is null)
        {
            return Result.Failure<(Project, PackRecord)>(new DomainError(ErrorCodes.NotFound, "The pack was not found.") { Field = "source.packId" });
        }

        var now = time.GetUtcNow();
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        var project = new Project
        {
            Kind = ProjectKind.Engine,
            PackId = pack.Id,
            Name = request.Name.Trim(),
            Description = description,
            CreatedAt = now,
            UpdatedAt = now,
        };
        project.Slug = await ProjectSlugs.UniqueAsync(db, project.Name, project.Id, cancellationToken);
        db.Projects.Add(project);
        db.ProjectMembers.Add(new ProjectMembership { ProjectId = project.Id, UserId = ownerId, Role = ProjectRole.Owner, CreatedAt = now });

        var llm = await projects.PlanLlmAsync(null, ownerId, cancellationToken);
        if (llm.IsSuccess)
        {
            db.ProjectLlmSettings.Add(new ProjectLlmSettings
            {
                ProjectId = project.Id,
                Provider = llm.Value.Provider,
                DefaultModel = llm.Value.DefaultModel,
                ModelsByAgent = new Dictionary<string, string>(llm.Value.ModelsByAgent, StringComparer.Ordinal),
                CredentialId = llm.Value.Binding?.Id,
                BoundByUserId = llm.Value.Binding?.UserId,
            });
        }

        db.ProjectNotificationSettings.Add(new ProjectNotificationSettings { ProjectId = project.Id, Channels = [] });
        db.AddEvent(
            EventTypes.ProjectCreated,
            project.Id,
            new { projectId = project.Id, name = project.Name, actor, kind = "engine", packId = pack.Slug },
            actor,
            now);
        await db.SaveChangesAsync(cancellationToken);
        LogCreated(logger, project.Id, pack.Slug);
        return Result.Success((project, pack));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Engine project {ProjectId} created (pack {PackId})")]
    private static partial void LogCreated(ILogger logger, Guid projectId, string? packId);
}
