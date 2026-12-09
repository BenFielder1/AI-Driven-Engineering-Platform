using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Apps;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.Api.Features.Apps;

/// <summary>
/// FR-472–FR-475 (1.0.0), SPEC §2, §6: a user's developer apps. Only the owner sees, edits or deletes an app (anyone else
/// gets 404); an admin may also read any app and disable it (§2). Rotating the secret, disabling, enabling and
/// creating an initial access token need a browser session: a PAT gets 403 <c>FORBIDDEN</c> (FR-473, FR-475). The rules
/// are <see cref="DeveloperAppRules"/> and <see cref="InitialAccessTokenRules"/>; the writes, shared with the auth host's
/// registration (FR-474), are <see cref="DeveloperAppStore"/>.
/// </summary>
public static partial class DeveloperAppEndpoints
{
    public const string Route = "/api/apps";

    public static IServiceCollection AddDeveloperApps(this IServiceCollection services)
    {
        services.AddTevrinDeveloperApps();
        services.AddOptions<DeveloperAppUrlOptions>()
            .BindConfiguration(DeveloperAppUrlOptions.SectionName)
            .Validate(o => DeveloperAppUrlOptions.IsBaseUrl(o.AuthBaseUrl), "App:AuthBaseUrl must be an absolute http(s) URL.")
            .Validate(o => DeveloperAppUrlOptions.IsBaseUrl(o.ConsumerBaseUrl), "App:ConsumerBaseUrl must be an absolute http(s) URL.")
            .ValidateOnStart();
        return services;
    }

    public static IEndpointRouteBuilder MapDeveloperAppEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Route)
            .WithTags("Apps")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/", ListDeveloperApps)
            .WithName("ListDeveloperApps")
            .WithSummary("FR-472, FR-476: the caller's apps, newest first. Never includes a client secret.");

        group.MapPost("/", CreateDeveloperApp)
            .WithName("CreateDeveloperApp")
            .WithSummary("FR-472: create an app and its OpenIddict client (confidential, client credentials). The client secret is returned once. 409 CONFLICT for a name the caller already uses, 409 LIMIT_EXCEEDED (reason apps) at 20 apps.")
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{appId:guid}", GetDeveloperApp)
            .WithName("GetDeveloperApp")
            .WithSummary("FR-472, FR-476: one app with its token, registration and consumer API endpoints (owner, or an admin). Never includes the client secret.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/{appId:guid}", UpdateDeveloperApp)
            .WithName("UpdateDeveloperApp")
            .WithSummary("FR-472: change the name, description or website (owner); send the version you read. 409 CONFLICT for a stale version or a name in use.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{appId:guid}", DeleteDeveloperApp)
            .WithName("DeleteDeveloperApp")
            .WithSummary("FR-472: delete the app and its client (owner); its client id then gets invalid_client.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        var session = group.MapGroup(string.Empty)
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        session.MapPost("/{appId:guid}/secret", RotateDeveloperAppSecret)
            .WithName("RotateDeveloperAppSecret")
            .WithSummary("FR-473: replace the client secret at once (the old one stops working); the new one is returned once. Owner, browser session only.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        session.MapPost("/{appId:guid}/disable", DisableDeveloperApp)
            .WithName("DisableDeveloperApp")
            .WithSummary("FR-473: disable the app (its token requests get invalid_client). Idempotent. Owner or admin, browser session only.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        session.MapPost("/{appId:guid}/enable", EnableDeveloperApp)
            .WithName("EnableDeveloperApp")
            .WithSummary("FR-473: enable a disabled app. Idempotent. Owner only, browser session only.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        session.MapPost("/initial-access-tokens", CreateInitialAccessToken)
            .WithName("CreateInitialAccessToken")
            .WithSummary("FR-475: an initial access token (tevrin_iat_…) for one RFC 7591 registration within 1 hour, returned once; only its hash is stored. 409 LIMIT_EXCEEDED (reason initialAccessTokens) with 5 unused, unexpired ones. Browser session only.")
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<Ok<List<DeveloperAppDto>>> ListDeveloperApps(ICurrentUser currentUser, TevrinDbContext db, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var apps = await db.DeveloperApps.AsNoTracking()
            .Where(a => a.OwnerUserId == userId)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .ToListAsync(cancellationToken);
        var counts = await db.AppPackAccess.AsNoTracking()
            .Where(g => g.State == AppPackAccessState.Active && db.DeveloperApps.Any(a => a.Id == g.AppId && a.OwnerUserId == userId))
            .GroupBy(g => g.AppId)
            .Select(g => new { AppId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.AppId, g => g.Count, cancellationToken);
        return TypedResults.Ok(apps.Select(a => ToDto(a, counts.GetValueOrDefault(a.Id))).ToList());
    }

    private static async Task<Results<Created<CreatedDeveloperAppDto>, ValidationProblem, ProblemHttpResult>> CreateDeveloperApp(
        CreateDeveloperAppRequest request,
        ICurrentUser currentUser,
        DeveloperAppStore store,
        IOptions<DeveloperAppUrlOptions> urls,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var fields = DeveloperAppRules.Validate(request.Name, request.Description, request.WebsiteUrl);
        if (fields.IsFailure)
        {
            return ApiProblems.Validation(fields.Error!);
        }

        var created = await store.CreateAsync(currentUser.RequiredUserId, fields.Value!, DeveloperAppStore.ViaApi, cancellationToken);
        if (created.IsFailure)
        {
            return ApiProblems.FromError(created.Error!);
        }

        var app = created.Value!.App;
        var logger = loggers.CreateLogger(typeof(DeveloperAppEndpoints));
        LogCreated(logger, app.Id);
        return TypedResults.Created($"{Route}/{app.Id}", new CreatedDeveloperAppDto(ToDetail(app, urls.Value, workflows: 0), created.Value.ClientSecret));
    }

    private static async Task<Results<Ok<DeveloperAppDetailDto>, ProblemHttpResult>> GetDeveloperApp(
        Guid appId,
        ICurrentUser currentUser,
        TevrinDbContext db,
        SystemRoleLookup roles,
        IOptions<DeveloperAppUrlOptions> urls,
        CancellationToken cancellationToken)
    {
        var app = await FindAsync(appId, currentUser, db, roles, adminMay: true, cancellationToken);
        return app is null ? NotFound() : TypedResults.Ok(ToDetail(app, urls.Value, await WorkflowCountAsync(db, app.Id, cancellationToken)));
    }

    private static async Task<Results<Ok<DeveloperAppDetailDto>, ValidationProblem, ProblemHttpResult>> UpdateDeveloperApp(
        Guid appId,
        UpdateDeveloperAppRequest request,
        ICurrentUser currentUser,
        TevrinDbContext db,
        SystemRoleLookup roles,
        DeveloperAppStore store,
        IOptions<DeveloperAppUrlOptions> urls,
        CancellationToken cancellationToken)
    {
        var app = await FindAsync(appId, currentUser, db, roles, adminMay: false, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        var fields = DeveloperAppRules.Validate(request.Name ?? app.Name, request.Description ?? app.Description, request.WebsiteUrl ?? app.WebsiteUrl);
        if (fields.IsFailure)
        {
            return ApiProblems.Validation(fields.Error!);
        }

        if (await store.NameTakenAsync(app.OwnerUserId, fields.Value!.Name, app.Id, cancellationToken))
        {
            return ApiProblems.FromError(DeveloperAppRules.NameTaken());
        }

        db.Entry(app).Property(a => a.Version).OriginalValue = request.Version;
        app.Version = request.Version + 1;
        app.Name = fields.Value.Name;
        app.Description = fields.Value.Description;
        app.WebsiteUrl = fields.Value.WebsiteUrl;
        return await SaveAsync(db, cancellationToken) is { } conflict ? conflict : TypedResults.Ok(ToDetail(app, urls.Value, await WorkflowCountAsync(db, app.Id, cancellationToken)));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteDeveloperApp(
        Guid appId,
        ICurrentUser currentUser,
        TevrinDbContext db,
        SystemRoleLookup roles,
        DeveloperAppStore store,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var app = await FindAsync(appId, currentUser, db, roles, adminMay: false, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        await store.DeleteAsync(app, currentUser.Actor, cancellationToken);
        var logger = loggers.CreateLogger(typeof(DeveloperAppEndpoints));
        LogDeleted(logger, appId);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<DeveloperAppSecretDto>, ProblemHttpResult>> RotateDeveloperAppSecret(
        Guid appId,
        ICurrentUser currentUser,
        TevrinDbContext db,
        SystemRoleLookup roles,
        DeveloperAppStore store,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var app = await FindAsync(appId, currentUser, db, roles, adminMay: false, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        // A concurrent delete: 404, as if it had already gone.
        if (await store.RotateSecretAsync(app, currentUser.Actor, cancellationToken) is not { } secret)
        {
            return NotFound();
        }

        var logger = loggers.CreateLogger(typeof(DeveloperAppEndpoints));
        LogRotated(logger, appId);
        return TypedResults.Ok(new DeveloperAppSecretDto(app.ClientId, secret));
    }

    private static Task<Results<Ok<DeveloperAppDetailDto>, ProblemHttpResult>> DisableDeveloperApp(
        Guid appId, ICurrentUser currentUser, TevrinDbContext db, SystemRoleLookup roles, DeveloperAppStore store, IOptions<DeveloperAppUrlOptions> urls, CancellationToken cancellationToken) =>
        SetStatusAsync(appId, DeveloperAppStatus.Disabled, currentUser, db, roles, store, urls.Value, cancellationToken);

    private static Task<Results<Ok<DeveloperAppDetailDto>, ProblemHttpResult>> EnableDeveloperApp(
        Guid appId, ICurrentUser currentUser, TevrinDbContext db, SystemRoleLookup roles, DeveloperAppStore store, IOptions<DeveloperAppUrlOptions> urls, CancellationToken cancellationToken) =>
        SetStatusAsync(appId, DeveloperAppStatus.Active, currentUser, db, roles, store, urls.Value, cancellationToken);

    private static async Task<Results<Ok<DeveloperAppDetailDto>, ProblemHttpResult>> SetStatusAsync(
        Guid appId,
        DeveloperAppStatus status,
        ICurrentUser currentUser,
        TevrinDbContext db,
        SystemRoleLookup roles,
        DeveloperAppStore store,
        DeveloperAppUrlOptions urls,
        CancellationToken cancellationToken)
    {
        // §2: an admin may disable any app, but only its owner enables it again.
        var app = await FindAsync(appId, currentUser, db, roles, adminMay: status == DeveloperAppStatus.Disabled, cancellationToken);
        if (app is null)
        {
            return NotFound();
        }

        try
        {
            await store.SetStatusAsync(app, status, currentUser.Actor, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Of(ErrorCodes.Conflict, "The app was changed at the same time. Try again.");
        }

        return TypedResults.Ok(ToDetail(app, urls, await WorkflowCountAsync(db, app.Id, cancellationToken)));
    }

    private static async Task<Results<Created<CreatedInitialAccessTokenDto>, ProblemHttpResult>> CreateInitialAccessToken(
        ICurrentUser currentUser,
        DeveloperAppStore store,
        IOptions<DeveloperAppUrlOptions> urls,
        CancellationToken cancellationToken)
    {
        var created = await store.CreateInitialAccessTokenAsync(currentUser.RequiredUserId, cancellationToken);
        if (created.IsFailure)
        {
            return ApiProblems.FromError(created.Error!);
        }

        var token = created.Value!.Token;
        return TypedResults.Created(
            $"{Route}/initial-access-tokens/{token.Id}",
            new CreatedInitialAccessTokenDto(token.Id, created.Value.PlainToken, token.ExpiresAt, urls.Value.Endpoints().RegistrationEndpoint));
    }

    /// <summary>The app when the caller owns it (or is an admin and <paramref name="adminMay"/>), else <c>null</c> (404,
    /// so an app's existence doesn't leak).</summary>
    private static async Task<DeveloperApp?> FindAsync(
        Guid appId, ICurrentUser currentUser, TevrinDbContext db, SystemRoleLookup roles, bool adminMay, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var app = await db.DeveloperApps.FirstOrDefaultAsync(a => a.Id == appId, cancellationToken);
        if (app is null || app.OwnerUserId == userId)
        {
            return app;
        }

        return adminMay && await roles.GetAsync(userId, cancellationToken) == SystemRole.Admin ? app : null;
    }

    private static async Task<ProblemHttpResult?> SaveAsync(TevrinDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiProblems.Of(ErrorCodes.Conflict, "The app was changed since you loaded it. Reload and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ApiProblems.FromError(DeveloperAppRules.NameTaken());
        }
    }

    private static ProblemHttpResult NotFound() => ApiProblems.NotFound("The app was not found.");

    /// <summary>FR-476, FR-486: how many workflows the app has active access to.</summary>
    private static Task<int> WorkflowCountAsync(TevrinDbContext db, Guid appId, CancellationToken cancellationToken) =>
        db.AppPackAccess.CountAsync(g => g.AppId == appId && g.State == AppPackAccessState.Active, cancellationToken);

    private static DeveloperAppDto ToDto(DeveloperApp a, int workflows) =>
        new(a.Id, a.Name, a.Description, a.WebsiteUrl, a.ClientId, a.Status, workflows, a.CreatedAt, a.LastUsedAt, a.Version);

    private static DeveloperAppDetailDto ToDetail(DeveloperApp a, DeveloperAppUrlOptions urls, int workflows) =>
        new(a.Id, a.Name, a.Description, a.WebsiteUrl, a.ClientId, a.Status, workflows, a.CreatedAt, a.LastUsedAt, a.Version, urls.Endpoints());

    [LoggerMessage(Level = LogLevel.Information, Message = "Developer app {AppId} created")]
    private static partial void LogCreated(ILogger logger, Guid appId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Developer app {AppId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid appId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Developer app {AppId} client secret rotated")]
    private static partial void LogRotated(ILogger logger, Guid appId);
}
