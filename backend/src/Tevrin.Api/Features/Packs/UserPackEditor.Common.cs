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
    /// (409) when it isn't an engine project bound to a user pack of its own (an SDLC project). FR-624 (1.1.0): a project
    /// following an official pack gets the official pack's row, and the editor reads its content
    /// (<see cref="OfficialPackContents"/>) instead of rows; a write makes the project copy first (<c>EditAsync</c>), so it
    /// never reaches the official row. A copy's origin is remembered for its compiles (<see cref="_copyOf"/>).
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

        if (project is { Kind: ProjectKind.Engine, PackId: { } packId })
        {
            var packs = track ? db.Packs : db.Packs.AsNoTracking();
            var found = await packs
                .Where(k => k.Id == packId)
                .Select(k => new { Pack = k, OriginSlug = db.Packs.Where(o => o.Id == k.OriginPackId && o.Kind == PackKind.Official).Select(o => o.Slug).FirstOrDefault() })
                .FirstOrDefaultAsync(cancellationToken);
            if (found?.Pack is { Kind: PackKind.User } own && own.ProjectId == projectId)
            {
                (_following, _copyOf) = (null, found.OriginSlug);
                return Result.Success(own);
            }

            if (found?.Pack is { Kind: PackKind.Official } official && officialPacks.Find(official.Slug) is { } content)
            {
                (_following, _copyOf) = (new FollowedPack(official.Id, content), official.Slug);
                return Result.Success(official);
            }
        }

        return Result.Failure<PackRecord>(new DomainError(ErrorCodes.ProjectKindMismatch, "This project's pack can't be edited here."));
    }

    /// <summary>FR-624: the official pack the project follows (its <c>packs</c> row and content), set by
    /// <see cref="PackOfAsync"/>; <c>null</c> for a pack of the project's own.</summary>
    private FollowedPack? _following;

    /// <summary>FR-624: the official pack id the project's pack comes from (followed or copied), for its compiles
    /// (<see cref="Engine.Runtime.Packs.UserPackRuns.OfficialNames"/>); <c>null</c> for a pack of its own.</summary>
    private string? _copyOf;

    private sealed record FollowedPack(Guid PackId, OfficialPackContent Content);

    /// <summary>The content of pack <paramref name="packId"/>: the followed official pack's, else its rows.</summary>
    private async Task<UserPackContent> ContentAsync(Guid packId, CancellationToken cancellationToken) =>
        _following is { } followed && followed.PackId == packId
            ? followed.Content.Content
            : await UserPackContents.LoadAsync(db, packId, cancellationToken);

    /// <summary>FR-624: the followed official pack's components of type <typeparamref name="T"/> as (untracked) rows, so
    /// reads show them as a copy would hold them. An official pack has no tools, flows or secrets of its own.</summary>
    private List<T> FollowedRows<T>(FollowedPack followed)
        where T : class
    {
        var (packId, content) = (followed.PackId, followed.Content.Content);
        IEnumerable<object> rows = typeof(T).Name switch
        {
            nameof(PackAgent) => content.Agents.Select(a => new PackAgent
            {
                PackId = packId,
                Key = a.Key,
                Title = a.Title,
                Description = a.Description,
                Prompt = a.Prompt,
                PromptVersion = a.PromptVersion,
                Model = a.Model,
                Provider = a.Provider,
                Tools = [.. a.Tools],
            }),
            nameof(PackArtifactTemplate) => content.Artifacts.Select(a => new PackArtifactTemplate
            {
                PackId = packId,
                Key = a.Key,
                Title = a.Title,
                Format = a.Format,
                Schema = a.Schema,
                Skeleton = a.Skeleton,
                Approval = a.Approval,
                Cascade = a.Cascade,
                Input = a.Input,
                Scope = a.Scope,
            }),
            nameof(PackTool) => content.Tools.Select(t => new PackTool
            {
                PackId = packId,
                Key = t.Key,
                Title = t.Title,
                Description = t.Description,
                InputSchema = t.InputSchema,
                Method = t.Method,
                Url = t.Url,
                Headers = new Dictionary<string, string>(t.Headers, StringComparer.Ordinal),
                Tier = t.Tier,
            }),
            nameof(PackRule) => content.Rules.Select(r => new PackRule
            {
                PackId = packId,
                Key = r.Key,
                Type = r.Type,
                Title = r.Title,
                Definition = r.Definition,
                Examples = r.Examples ?? "[]",
            }),
            nameof(PackFlow) => content.Flows.Select(f => new PackFlow { PackId = packId, Key = f.Key, Title = f.Title, Kind = f.Kind, Config = f.Config }),
            nameof(PackPipeline) => content.Pipelines.Select(p => new PackPipeline
            {
                PackId = packId,
                Key = p.Key,
                Title = p.Title,
                Mode = p.Mode,
                Yaml = p.Yaml,
                Canvas = p.Canvas,
            }),
            _ => [],
        };
        return [.. rows.Cast<T>().OrderBy(KeyOf, StringComparer.Ordinal)];
    }

    /// <summary>A component row's key.</summary>
    private static string KeyOf(object row) => row switch
    {
        PackAgent a => a.Key,
        PackArtifactTemplate a => a.Key,
        PackTool t => t.Key,
        PackRule r => r.Key,
        PackFlow f => f.Key,
        PackPipeline p => p.Key,
        _ => throw new ArgumentException($"'{row.GetType().Name}' isn't a pack component.", nameof(row)),
    };

    private async Task<UserPackDto> ToDtoAsync(PackRecord pack, CancellationToken cancellationToken)
    {
        var id = pack.Id;
        UserPackCountsDto counts;
        if (_following is { } followed && followed.PackId == id)
        {
            var c = followed.Content.Content;
            counts = new UserPackCountsDto(c.Agents.Count, c.Artifacts.Count, c.Tools.Count, c.Flows.Count, c.Pipelines.Count, c.SecretNames.Count, c.Rules.Count);
        }
        else
        {
            counts = new UserPackCountsDto(
                await db.PackAgents.CountAsync(a => a.PackId == id, cancellationToken),
                await db.PackArtifactTemplates.CountAsync(a => a.PackId == id, cancellationToken),
                await db.PackTools.CountAsync(t => t.PackId == id, cancellationToken),
                await db.PackFlows.CountAsync(f => f.PackId == id, cancellationToken),
                await db.PackPipelines.CountAsync(p => p.PackId == id, cancellationToken),
                await db.PackSecrets.CountAsync(s => s.PackId == id, cancellationToken),
                await db.PackRules.CountAsync(r => r.PackId == id, cancellationToken));
        }

        var readiness = await ReadinessAsync(id, cancellationToken);
        if (_copyOf is not null)
        {
            readiness = readiness with { CanPublish = false }; // FR-625: an official pack and its copy are never published.
        }

        return new UserPackDto(pack.Id, pack.Slug, pack.Title, counts, pack.RowVersion, readiness)
        {
            Source = _following is not null ? PackSourceDto.Official : _copyOf is not null ? PackSourceDto.Copy : PackSourceDto.Own,
            Origin = _copyOf,
        };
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
        var rows = _following is { } followed
            ? FollowedRows<T>(followed)
            : await set.AsNoTracking()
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
        var rows = _following is { } followed
            ? FollowedRows<T>(followed)
            : await set.AsNoTracking()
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
        if (_following is { } followed && followed.PackId == packId)
        {
            return UserPackUsage.UsersOf(followed.Content.Content);
        }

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
        var row = _following is { } followed
            ? FollowedRows<T>(followed).FirstOrDefault(e => KeyOf(e) == key)
            : await set.FirstOrDefaultAsync(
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

        if (_following is not null)
        {
            // FR-624: writes make the project copy first (EditAsync); the official pack's row never takes a component.
            throw new InvalidOperationException("A write reached a project's followed official pack before its copy was made.");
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

    /// <summary>Runs an add in a transaction (its count check holds the pack row's lock), committed when it succeeds. Inside
    /// a write's own transaction (FR-624's <c>EditAsync</c>) it joins that one, which commits.</summary>
    private async Task<Result<T>> InPackTransactionAsync<T>(Func<Task<Result<T>>> add, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return await add();
        }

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
            var content = await ContentAsync(packId, cancellationToken);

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

    /// <summary>
    /// The update applies only when the row's token is still <paramref name="version"/> (xmin; else 409). FR-624: in the
    /// save that made the project copy, the client's version is the official content's (it had no rows), so it isn't
    /// checked: the copy's rows are new in this transaction.
    /// </summary>
    private void Expect<T>(T row, uint version)
        where T : class
    {
        var entry = db.Entry(row);
        if (entry.State == EntityState.Detached)
        {
            throw new InvalidOperationException("An update reached an untracked pack component (a followed official pack's).");
        }

        if (!_freshCopy)
        {
            entry.Property(RowVersionColumn).OriginalValue = version;
        }
    }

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
