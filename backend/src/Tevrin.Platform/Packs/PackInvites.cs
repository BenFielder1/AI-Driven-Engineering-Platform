using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Packs;

/// <summary>FR-482: an invited address as the pack's Owners see it: who added it (display name; <c>null</c> once that
/// account is deleted) and when.</summary>
public sealed record PackInviteView(string Email, DateTimeOffset AddedAt, Guid? AddedBy, string? AddedByName);

/// <summary>
/// FR-482, §4.108 (1.0.0, M101): a pack's private invite list, managed by its Owners (the endpoints check the role). Up to
/// 200 addresses (<see cref="PackInviteRules"/>). Adding or removing one takes effect at once: browsing and the listing
/// read the list on each request, and removing one revokes the access of that account's apps
/// (<see cref="IPackAccessRevocation"/>) in the same transaction. When SMTP is configured, each newly invited
/// address gets one notice with the listing link, sent by a background job, so a failed send never fails the request.
/// Each change locks the pack row and commits with its audit event.
/// </summary>
public sealed class PackInvites(
    TevrinDbContext db,
    JobEnqueuer jobs,
    IEmailTransport email,
    IPackAccessRevocation revocation,
    TimeProvider time)
{
    /// <summary>FR-482: the invited addresses, oldest first.</summary>
    public async Task<Result<IReadOnlyList<PackInviteView>>> ListAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await UserPackOf.FindAsync(db, projectId, cancellationToken);
        return pack.IsFailure
            ? Result.Failure<IReadOnlyList<PackInviteView>>(pack.Error!)
            : Result.Success(await ViewAsync(pack.Value.Id, cancellationToken));
    }

    /// <summary>
    /// FR-482: invites <paramref name="emails"/> (those already invited are skipped) and returns the whole list. 400
    /// <c>VALIDATION</c> listing every bad address; 409 <c>LIMIT_EXCEEDED</c> when the list would pass 200.
    /// </summary>
    public async Task<Result<IReadOnlyList<PackInviteView>>> AddAsync(Guid projectId, IReadOnlyList<string?>? emails, PackActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var sent = PackInviteRules.Normalize(emails);
        if (sent.IsFailure)
        {
            return Result.Failure<IReadOnlyList<PackInviteView>>(sent.Error!);
        }

        var found = await UserPackOf.FindAsync(db, projectId, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<IReadOnlyList<PackInviteView>>(found.Error!);
        }

        var pack = found.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(pack.Id, cancellationToken);
        var existing = await db.PackInvites.Where(i => i.PackId == pack.Id).Select(i => i.Email).ToListAsync(cancellationToken);
        var added = PackInviteRules.NewAddresses(sent.Value, existing);
        if (PackInviteRules.CheckLimit(existing.Count, added.Count) is { } full)
        {
            return Result.Failure<IReadOnlyList<PackInviteView>>(full);
        }

        if (added.Count > 0)
        {
            // Each address is inserted on its own with ON CONFLICT DO NOTHING, so one the database's citext comparison
            // already holds (it can differ from ours for a few non-ASCII letters) is skipped and the rest are still added.
            var now = time.GetUtcNow();
            var inserted = new List<string>(added.Count);
            foreach (var address in added)
            {
                // added_by is nullable: send it typed (uuid), so a null is never an untyped parameter.
                var addedBy = new NpgsqlParameter("added_by", NpgsqlDbType.Uuid) { Value = (object?)actor.UserId ?? DBNull.Value };
                if (await db.Database.ExecuteSqlAsync(
                        $"INSERT INTO pack_invites (pack_id, email, added_by, added_at) VALUES ({pack.Id}, {address}, {addedBy}, {now}) ON CONFLICT DO NOTHING",
                        cancellationToken) == 1)
                {
                    inserted.Add(address);
                }
            }

            // The listing link needs the slug, set at the first publish: before it there is nothing to link to. One notice
            // per (pack, address) ever, so removing and adding an address again doesn't email it twice.
            if (email.IsConfigured && pack.Slug is not null)
            {
                foreach (var address in inserted)
                {
                    var normalized = ListingVisibilityRules.NormalizeEmail(address);
                    if (await db.Database.ExecuteSqlAsync(
                            $"INSERT INTO pack_invite_notices (pack_id, email, queued_at) VALUES ({pack.Id}, {normalized}, {now}) ON CONFLICT DO NOTHING",
                            cancellationToken) == 1)
                    {
                        await jobs.EnqueueAsync(PlatformJobTypes.PackInviteNotice, new PackInviteNoticeJob(pack.Id, address), null, cancellationToken, now);
                    }
                }
            }

            if (inserted.Count > 0)
            {
                db.AddEvent(EventTypes.PackInviteAdded, null, new { projectId, packId = pack.Id, slug = pack.Slug, emails = inserted }, actor.Actor, now);
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(await ViewAsync(pack.Id, cancellationToken));
    }

    /// <summary>
    /// FR-482: removes <paramref name="address"/> (matched as §4.108 compares addresses) and revokes the access of that
    /// account's apps, at once. 404 <c>NOT_FOUND</c> when it isn't invited.
    /// </summary>
    public async Task<Result> RemoveAsync(Guid projectId, string? address, PackActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var found = await UserPackOf.FindAsync(db, projectId, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure(found.Error!);
        }

        var pack = found.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(pack.Id, cancellationToken);
        var invites = await db.PackInvites.Where(i => i.PackId == pack.Id).ToListAsync(cancellationToken);
        var invite = invites.FirstOrDefault(i => ListingVisibilityRules.EmailMatches(address, i.Email));
        if (invite is null)
        {
            return Result.Failure(new DomainError(ErrorCodes.NotFound, "That address isn't invited to this pack."));
        }

        db.PackInvites.Remove(invite);
        if (pack.Slug is not null)
        {
            await revocation.RevokeHiddenAsync(pack.Id, ScopeRequestRules.PackScope(pack.Slug), AccessRevocationReasons.Uninvited, actor.Actor, cancellationToken);
        }

        var now = time.GetUtcNow();
        db.AddEvent(EventTypes.PackInviteRemoved, null, new { projectId, packId = pack.Id, slug = pack.Slug, email = invite.Email }, actor.Actor, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<IReadOnlyList<PackInviteView>> ViewAsync(Guid packId, CancellationToken cancellationToken)
    {
        var rows = await (
            from i in db.PackInvites.AsNoTracking()
            where i.PackId == packId
            join u in db.Users.AsNoTracking() on i.AddedBy equals (Guid?)u.Id into users
            from u in users.DefaultIfEmpty()
            orderby i.AddedAt, i.Email
            select new PackInviteView(i.Email, i.AddedAt, i.AddedBy, u == null ? null : u.Name))
            .ToListAsync(cancellationToken);
        return rows;
    }

    private Task<int> LockAsync(Guid packId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT id FROM packs WHERE id = {packId} FOR UPDATE", cancellationToken);
}
