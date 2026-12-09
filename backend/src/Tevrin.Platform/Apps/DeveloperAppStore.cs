using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenIddict.Abstractions;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Apps;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.Platform.Apps;

/// <summary>A new app with its client secret, which is never shown again (FR-473).</summary>
public sealed record CreatedDeveloperApp(DeveloperApp App, string ClientSecret);

/// <summary>FR-474: the outcome of a registration, in types the auth host may use (no engine types, FR-502): the new app,
/// or the <c>errorCode</c> (<c>LIMIT_EXCEEDED</c>, <c>CONFLICT</c>) that refused it.</summary>
public sealed record DeveloperAppRegistration(CreatedDeveloperApp? Created, string? ErrorCode);

/// <summary>A new initial access token with the plain token, which is never shown again (FR-475).</summary>
public sealed record CreatedInitialAccessToken(InitialAccessToken Token, string PlainToken);

/// <summary>
/// FR-472–FR-475 (1.0.0): the writes of developer apps shared by the API (<c>/api/apps…</c>) and the auth host's RFC 7591
/// registration (FR-474), so both create the same app and OpenIddict client. Each change and its audit event commit in one
/// transaction, joining the caller's when one is open (the registration claims its initial access token in it first). The
/// rules are <see cref="DeveloperAppRules"/> and <see cref="InitialAccessTokenRules"/>. Uses no Data Protection
/// (the auth host has none, FR-477): the client secret is stored only as OpenIddict's hash.
/// </summary>
public sealed class DeveloperAppStore(TevrinDbContext db, IOpenIddictApplicationManager applications, TimeProvider time)
{
    /// <summary><c>via</c> of <see cref="EventTypes.AppRegistered"/>: created with <c>POST /api/apps</c>.</summary>
    public const string ViaApi = "api";

    /// <summary><c>via</c> of <see cref="EventTypes.AppRegistered"/>: created by RFC 7591 registration.</summary>
    public const string ViaRegistration = "registration";

    /// <summary>
    /// FR-472: creates the app and its confidential client-credentials client (token endpoint and grant permissions only;
    /// scope permissions come with access grants, §4.109) in one transaction. 409 <c>LIMIT_EXCEEDED</c> at 20 apps and 409
    /// <c>CONFLICT</c> for a name the owner already uses. The owner's row is locked so concurrent creates count correctly.
    /// </summary>
    public async Task<Result<CreatedDeveloperApp>> CreateAsync(Guid ownerId, DeveloperAppFields fields, string via, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var owned = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            await LockUserAsync(ownerId, cancellationToken);
            var count = await db.DeveloperApps.CountAsync(a => a.OwnerUserId == ownerId, cancellationToken);
            if (DeveloperAppRules.CheckAdd(count) is { } limit)
            {
                return Result.Failure<CreatedDeveloperApp>(limit);
            }

            if (await NameTakenAsync(ownerId, fields.Name, exceptAppId: null, cancellationToken))
            {
                return Result.Failure<CreatedDeveloperApp>(DeveloperAppRules.NameTaken());
            }

            var now = time.GetUtcNow();
            var secret = DeveloperAppRules.FormatClientSecret(RandomNumberGenerator.GetBytes(DeveloperAppRules.ClientSecretBytes));
            var app = new DeveloperApp
            {
                OwnerUserId = ownerId,
                Name = fields.Name,
                Description = fields.Description,
                WebsiteUrl = fields.WebsiteUrl,
                ClientId = DeveloperAppRules.FormatClientId(RandomNumberGenerator.GetBytes(DeveloperAppRules.ClientIdBytes)),
                Status = DeveloperAppStatus.Active,
                CreatedAt = now,
            };
            db.DeveloperApps.Add(app);
            db.AddHostEvent(EventTypes.AppRegistered, new { appId = app.Id, clientId = app.ClientId, name = app.Name, via }, ownerId.ToString(), now);

            // OpenIddict's store saves the context, so the app row and the event are written with the client.
            await applications.CreateAsync(ClientDescriptor(app, secret), cancellationToken);
            if (owned is not null)
            {
                await owned.CommitAsync(cancellationToken);
            }

            return Result.Success(new CreatedDeveloperApp(app, secret));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            Discard();
            return Result.Failure<CreatedDeveloperApp>(DeveloperAppRules.NameTaken());
        }
        finally
        {
            if (owned is not null)
            {
                await owned.DisposeAsync();
            }
        }
    }

    /// <summary>FR-474: <see cref="CreateAsync"/> for the RFC 7591 registration (<c>via</c> <see cref="ViaRegistration"/>).</summary>
    public async Task<DeveloperAppRegistration> RegisterAsync(Guid ownerId, DeveloperAppFields fields, CancellationToken cancellationToken)
    {
        var created = await CreateAsync(ownerId, fields, ViaRegistration, cancellationToken);
        return created.IsSuccess ? new DeveloperAppRegistration(created.Value, null) : new DeveloperAppRegistration(null, created.Error!.Code);
    }

    /// <summary>FR-472: whether another of the owner's apps has this name (case-insensitive: the column is citext).</summary>
    public Task<bool> NameTakenAsync(Guid ownerId, string name, Guid? exceptAppId, CancellationToken cancellationToken) =>
        db.DeveloperApps.AnyAsync(a => a.OwnerUserId == ownerId && a.Name == name && a.Id != exceptAppId, cancellationToken);

    /// <summary>FR-473: replaces the client secret at once (OpenIddict keeps only the new hash) and returns the new one;
    /// <c>null</c> when the app (or its client) was deleted concurrently (the endpoint answers 404).</summary>
    public async Task<string?> RotateSecretAsync(DeveloperApp app, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The app's lock serialises this client update with access changes to its permissions (M102), which would
        // otherwise race on the client's concurrency token. No row locked: the app is gone.
        if (await Access.AccessLocks.AppsAsync(db, [app.Id], cancellationToken) == 0)
        {
            return null;
        }

        var secret = DeveloperAppRules.FormatClientSecret(RandomNumberGenerator.GetBytes(DeveloperAppRules.ClientSecretBytes));
        if (await applications.FindByClientIdAsync(app.ClientId, cancellationToken) is not { } client)
        {
            return null;
        }

        db.AddHostEvent(EventTypes.AppSecretRotated, new { appId = app.Id, clientId = app.ClientId }, actor, time.GetUtcNow());

        // Saves the context too (the event).
        await applications.UpdateAsync(client, secret, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return secret;
    }

    /// <summary>FR-473: disables or enables the app (idempotent; an event only when the status changes). A stale
    /// <c>version</c> (a concurrent owner edit) throws <see cref="DbUpdateConcurrencyException"/>.</summary>
    public async Task SetStatusAsync(DeveloperApp app, DeveloperAppStatus status, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Status == status)
        {
            return;
        }

        app.Status = status;
        app.Version++;
        db.AddHostEvent(
            status == DeveloperAppStatus.Disabled ? EventTypes.AppDisabled : EventTypes.AppEnabled,
            new { appId = app.Id, clientId = app.ClientId },
            actor,
            time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// FR-472: deletes the app and its client, with the client's authorizations and tokens (OpenIddict's store), in one
    /// transaction; afterwards the client id gets <c>invalid_client</c>. Its access grants and secret values (M102) go with it
    /// (cascade), and its workspaces (FR-500): their projects are deleted first, with their runs, artifacts and events.
    /// </summary>
    public async Task DeleteAsync(DeveloperApp app, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // FR-500: the workspace projects (an app_workspaces row only cascades from its project, not to it). Only this path
        // deletes them: a database cascade from the owner (users → developer_apps → app_workspaces) would leave the projects
        // behind. Nothing deletes a user today; whatever does later must delete their apps through here first.
        var workspaceProjects = db.AppWorkspaces.Where(w => w.AppId == app.Id).Select(w => w.ProjectId);
        await db.Projects.Where(p => workspaceProjects.Contains(p.Id)).ExecuteDeleteAsync(cancellationToken);

        // The owner asked to delete: no concurrency check (a concurrent edit or last-use write doesn't stop it).
        await db.DeveloperApps.Where(a => a.Id == app.Id).ExecuteDeleteAsync(cancellationToken);
        db.Entry(app).State = EntityState.Detached;
        db.AddHostEvent(EventTypes.AppDeleted, new { appId = app.Id, clientId = app.ClientId }, actor, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        if (await applications.FindByClientIdAsync(app.ClientId, cancellationToken) is { } client)
        {
            await applications.DeleteAsync(client, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>FR-475: creates a <c>tevrin_iat_…</c> token valid for one hour; 409 <c>LIMIT_EXCEEDED</c> when the user
    /// already holds five usable ones. Only the hash is stored.</summary>
    public async Task<Result<CreatedInitialAccessToken>> CreateInitialAccessTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockUserAsync(userId, cancellationToken);
        var now = time.GetUtcNow();
        var live = await db.InitialAccessTokens.CountAsync(t => t.UserId == userId && t.UsedAt == null && t.ExpiresAt > now, cancellationToken);
        if (InitialAccessTokenRules.CheckAdd(live) is { } limit)
        {
            return Result.Failure<CreatedInitialAccessToken>(limit);
        }

        var plain = InitialAccessTokenRules.Format(RandomNumberGenerator.GetBytes(InitialAccessTokenRules.SecretBytes));
        var token = new InitialAccessToken
        {
            UserId = userId,
            TokenHash = InitialAccessTokenRules.Hash(plain),
            CreatedAt = now,
            ExpiresAt = InitialAccessTokenRules.ExpiresAt(now),
        };
        db.InitialAccessTokens.Add(token);
        db.AddHostEvent(EventTypes.AppInitialAccessTokenCreated, new { tokenId = token.Id, expiresAt = token.ExpiresAt }, userId.ToString(), now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new CreatedInitialAccessToken(token, plain));
    }

    /// <summary>
    /// FR-474, FR-475: spends an initial access token and returns its user, or <c>null</c> when the token is malformed,
    /// unknown, expired or used. Run it inside the registration's transaction: the conditional update locks the row, so of
    /// two concurrent uses only one succeeds, and a registration that fails afterwards rolls the use back.
    /// </summary>
    public async Task<Guid?> ClaimInitialAccessTokenAsync(string? token, CancellationToken cancellationToken)
    {
        if (!InitialAccessTokenRules.IsWellFormed(token))
        {
            return null;
        }

        var hash = InitialAccessTokenRules.Hash(token!);
        var now = time.GetUtcNow();
        var row = await db.InitialAccessTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.Id, t.UserId, t.ExpiresAt, t.UsedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null || !InitialAccessTokenRules.IsUsable(row.ExpiresAt, row.UsedAt, now))
        {
            return null;
        }

        var claimed = await db.InitialAccessTokens
            .Where(t => t.Id == row.Id && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.UsedAt, now), cancellationToken);
        return claimed == 1 ? row.UserId : null;
    }

    /// <summary>The OpenIddict client of an app: confidential, client credentials at the token endpoint, no scopes yet.</summary>
    public static OpenIddictApplicationDescriptor ClientDescriptor(DeveloperApp app, string secret)
    {
        ArgumentNullException.ThrowIfNull(app);
        return new OpenIddictApplicationDescriptor
        {
            ClientId = app.ClientId,
            ClientSecret = secret,
            ClientType = ClientTypes.Confidential,
            Permissions = { Permissions.Endpoints.Token, Permissions.GrantTypes.ClientCredentials },
        };
    }

    private Task<int> LockUserAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT id FROM users WHERE id = {userId} FOR UPDATE", cancellationToken);

    private void Discard()
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
        {
            entry.State = EntityState.Detached;
        }
    }
}
