using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>The pack lookup, the component CRUD shared by every kind and the concurrency handling.</summary>
internal sealed partial class UserPackEditor
{
    private const string PackIdColumn = nameof(PackAgent.PackId);
    private const string KeyColumn = nameof(PackAgent.Key);
    private const string RowVersionColumn = nameof(PackAgent.RowVersion);

    /// <summary>
    /// The engine project's own user pack: <c>NOT_FOUND</c> when the project doesn't exist, <c>PROJECT_KIND_MISMATCH</c>
    /// (409) when it isn't an engine project bound to a user pack of its own (an SDLC project, or one on an official pack).
    /// </summary>
    private async Task<Result<PackRecord>> PackOfAsync(Guid projectId, CancellationToken cancellationToken, bool track = false)
    {
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Kind, p.PackId })
            .FirstOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return Result.Failure<PackRecord>(new DomainError(ErrorCodes.NotFound, "The project was not found."));
        }

        var packs = track ? db.Packs : db.Packs.AsNoTracking();
        var pack = project is { Kind: ProjectKind.Engine, PackId: { } packId }
            ? await packs.FirstOrDefaultAsync(k => k.Id == packId && k.Kind == PackKind.User && k.ProjectId == projectId, cancellationToken)
            : null;
        return pack is null
            ? Result.Failure<PackRecord>(new DomainError(ErrorCodes.ProjectKindMismatch, "This project's pack can't be edited here."))
            : Result.Success(pack);
    }

    private async Task<UserPackDto> ToDtoAsync(PackRecord pack, CancellationToken cancellationToken)
    {
        var id = pack.Id;
        var counts = new UserPackCountsDto(
            await db.PackAgents.CountAsync(a => a.PackId == id, cancellationToken),
            await db.PackArtifactTemplates.CountAsync(a => a.PackId == id, cancellationToken),
            await db.PackTools.CountAsync(t => t.PackId == id, cancellationToken),
            await db.PackFlows.CountAsync(f => f.PackId == id, cancellationToken),
            await db.PackPipelines.CountAsync(p => p.PackId == id, cancellationToken),
            await db.PackSecrets.CountAsync(s => s.PackId == id, cancellationToken),
            await db.PackRules.CountAsync(r => r.PackId == id, cancellationToken));
        return new UserPackDto(pack.Id, pack.Slug, pack.Title, counts, pack.RowVersion, await ReadinessAsync(id, cancellationToken));
    }

    private async Task<Result<IReadOnlyList<TDto>>> ListAsync<T, TDto>(
        Guid projectId, DbSet<T> set, Func<T, TDto> toDto, CancellationToken cancellationToken)
        where T : class
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<IReadOnlyList<TDto>>(pack.Error!);
        }

        var packId = pack.Value.Id;
        var rows = await set.AsNoTracking()
            .Where(e => EF.Property<Guid>(e, PackIdColumn) == packId)
            .OrderBy(e => EF.Property<string>(e, KeyColumn))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<TDto>>([.. rows.Select(toDto)]);
    }

    private async Task<Result<TDto>> GetAsync<T, TDto>(
        Guid projectId, DbSet<T> set, string key, Func<T, TDto> toDto, CancellationToken cancellationToken)
        where T : class
    {
        var found = await FindAsync(projectId, set, key, cancellationToken);
        return found.IsFailure ? Result.Failure<TDto>(found.Error!) : Result.Success(toDto(found.Value));
    }

    /// <summary>FR-453, FR-454, FR-458: lists a kind whose rows show what uses them; the usage is worked out once.</summary>
    private async Task<Result<IReadOnlyList<TDto>>> ListUsedAsync<T, TDto>(
        Guid projectId, DbSet<T> set, Func<T, UserPackUsers, TDto> toDto, CancellationToken cancellationToken)
        where T : class
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<IReadOnlyList<TDto>>(pack.Error!);
        }

        var packId = pack.Value.Id;
        var rows = await set.AsNoTracking()
            .Where(e => EF.Property<Guid>(e, PackIdColumn) == packId)
            .OrderBy(e => EF.Property<string>(e, KeyColumn))
            .ToListAsync(cancellationToken);
        var users = rows.Count == 0 ? new UserPackUsers() : await UsersAsync(packId, cancellationToken);
        return Result.Success<IReadOnlyList<TDto>>([.. rows.Select(r => toDto(r, users))]);
    }

    private async Task<Result<TDto>> GetUsedAsync<T, TDto>(
        Guid projectId, DbSet<T> set, string key, Func<T, UserPackUsers, TDto> toDto, CancellationToken cancellationToken)
        where T : class
    {
        var found = await FindAsync(projectId, set, key, cancellationToken);
        return found.IsFailure ? Result.Failure<TDto>(found.Error!) : Result.Success(toDto(found.Value, await UsersAsync(found.Value, cancellationToken)));
    }

    /// <summary>Saves, then answers with the row and what uses it (a pipeline may name a component before it exists).</summary>
    private async Task<Result<TDto>> SavedUsedAsync<T, TDto>(T row, Func<T, UserPackUsers, TDto> toDto, CancellationToken cancellationToken)
        where T : class =>
        await SaveAsync(cancellationToken) is { } error
            ? Result.Failure<TDto>(error)
            : Result.Success(toDto(row, await UsersAsync(row, cancellationToken)));

    private Task<UserPackUsers> UsersAsync<T>(T row, CancellationToken cancellationToken)
        where T : class =>
        UsersAsync((Guid)db.Entry(row).Property(PackIdColumn).CurrentValue!, cancellationToken);

    /// <summary>What uses each agent, template and flow: only the pipelines and flows are read (tools' users are agents,
    /// read by <c>AgentToolsAsync</c>).</summary>
    private async Task<UserPackUsers> UsersAsync(Guid packId, CancellationToken cancellationToken)
    {
        var flows = await db.PackFlows.AsNoTracking().Where(f => f.PackId == packId).ToListAsync(cancellationToken);
        var pipelines = await db.PackPipelines.AsNoTracking().Where(p => p.PackId == packId).ToListAsync(cancellationToken);
        return UserPackUsage.UsersOf(new UserPackContent
        {
            Flows = [.. flows.Select(f => new UserPackFlow(f.Key, f.Title, f.Kind, f.Config))],
            Pipelines = [.. pipelines.Select(p => new UserPackPipeline(p.Key, p.Title, p.Mode, p.Canvas, p.Yaml))],
        });
    }

    /// <summary>The tracked component <paramref name="key"/> of the project's user pack, or <c>NOT_FOUND</c>.</summary>
    private async Task<Result<T>> FindAsync<T>(Guid projectId, DbSet<T> set, string key, CancellationToken cancellationToken)
        where T : class
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<T>(pack.Error!);
        }

        var packId = pack.Value.Id;
        var row = await set.FirstOrDefaultAsync(
            e => EF.Property<Guid>(e, PackIdColumn) == packId && EF.Property<string>(e, KeyColumn) == key, cancellationToken);
        return row is null
            ? Result.Failure<T>(new DomainError(ErrorCodes.NotFound, $"'{key}' was not found in this pack."))
            : Result.Success(row);
    }

    /// <summary>
    /// The pack a new component <paramref name="key"/> of <paramref name="kind"/> is added to: the key must have the kind's
    /// shape (<c>VALIDATION</c>), be unused in the pack (<c>CONFLICT</c>) and fit the kind's limit (<c>LIMIT_EXCEEDED</c>).
    /// </summary>
    private async Task<Result<PackRecord>> NewComponentAsync<T>(
        Guid projectId, DbSet<T> set, PackComponentKind kind, string? key, CancellationToken cancellationToken)
        where T : class
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return pack;
        }

        if (PackKeys.CheckKey(kind, key) is { } invalid)
        {
            return Result.Failure<PackRecord>(invalid);
        }

        // The pack row is locked until the add commits (InPackTransactionAsync), so two adds can't both pass the limit.
        var packId = pack.Value.Id;
        await db.Database.ExecuteSqlAsync($"SELECT id FROM packs WHERE id = {packId} FOR UPDATE", cancellationToken);
        var existing = set.AsNoTracking().Where(e => EF.Property<Guid>(e, PackIdColumn) == packId);
        if (await existing.AnyAsync(e => EF.Property<string>(e, KeyColumn) == key, cancellationToken))
        {
            return Result.Failure<PackRecord>(KeyTaken(key!));
        }

        return PackLimits.CheckAdd(kind, await existing.CountAsync(cancellationToken)) is { } limit
            ? Result.Failure<PackRecord>(limit)
            : pack;
    }

    /// <summary>Runs an add in a transaction (its count check holds the pack row's lock), committed when it succeeds.</summary>
    private async Task<Result<T>> InPackTransactionAsync<T>(Func<Task<Result<T>>> add, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await add();
        if (result.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// Deletes component <paramref name="key"/>. <paramref name="version"/>, when sent, must be current; a component a
    /// pipeline still uses can't be deleted (<c>CONFLICT</c> naming the pipelines, §4.103).
    /// </summary>
    private async Task<Result> DeleteAsync<T>(
        Guid projectId, DbSet<T> set, PackComponentKind kind, string key, uint? version, CancellationToken cancellationToken)
        where T : class
    {
        var row = await FindAsync(projectId, set, key, cancellationToken);
        if (row.IsFailure)
        {
            return Result.Failure(row.Error!);
        }

        if (kind != PackComponentKind.Pipeline)
        {
            var packId = (Guid)db.Entry(row.Value).Property(PackIdColumn).CurrentValue!;
            var content = await UserPackContents.LoadAsync(db, packId, cancellationToken);

            // The pipelines, then (FR-458) the flows arranging an agent as "flow <key>" and (FR-455) the agents that may
            // call a tool as "agent <key>": the same list a component's usedBy shows.
            if (UserPackUsage.UsersOf(content).Of(kind, key) is { Count: > 0 } users)
            {
                return Result.Failure(new DomainError(ErrorCodes.Conflict, $"'{key}' is used by {string.Join(", ", users)}; remove it there first.")
                {
                    Details = users,
                });
            }
        }

        if (version is { } expected)
        {
            Expect(row.Value, expected);
        }

        set.Remove(row.Value);
        return await SaveAsync(cancellationToken) is { } error ? Result.Failure(error) : Result.Success();
    }

    /// <summary>The update applies only when the row's token is still <paramref name="version"/> (xmin; else 409).</summary>
    private void Expect<T>(T row, uint version)
        where T : class =>
        db.Entry(row).Property(RowVersionColumn).OriginalValue = version;

    private async Task<Result<TDto>> SavedAsync<T, TDto>(T row, Func<T, TDto> toDto, CancellationToken cancellationToken)
        where T : class =>
        await SaveAsync(cancellationToken) is { } error ? Result.Failure<TDto>(error) : Result.Success(toDto(row));

    /// <summary>Saves; a stale token or a key another save took first is <c>CONFLICT</c>.</summary>
    private async Task<DomainError?> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return new DomainError(ErrorCodes.Conflict, "Someone else changed this first. Reload and try again.");
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return new DomainError(ErrorCodes.Conflict, "That key is already used in this pack.");
        }
    }

    private static DomainError KeyTaken(string key) =>
        new(ErrorCodes.Conflict, $"'{key}' is already used in this pack.") { Field = PackKeys.KeyField };
}
