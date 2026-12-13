using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Platform.Accounts;

/// <summary>
/// FR-537, §4.125 (1.0.0, M109): the <c>sign_in_tickets</c> table, shared by the hosts: <c>api</c> makes tickets and completes
/// links, <c>auth</c> redeems, confirms and prunes them. The plain ticket is returned once by <see cref="CreateAsync"/> and
/// never stored or logged. Using a ticket is a conditional update, so two redemptions can't both succeed. The rules are
/// <see cref="SignInTicketRules"/>.
/// </summary>
public sealed class SignInTicketStore(TevrinDbContext db, TimeProvider time)
{
    /// <summary>Stores a ticket and returns the plain value (for <c>{issuer}account/external?ticket=…</c>).</summary>
    public async Task<string> CreateAsync(
        string purpose, Guid userId, string idp, string? providerKey, string bindingHash, string? returnUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(purpose);
        ArgumentNullException.ThrowIfNull(idp);
        ArgumentNullException.ThrowIfNull(bindingHash);
        var ticket = SignInTicketRules.Format(RandomNumberGenerator.GetBytes(SignInTicketRules.SecretBytes));
        var now = time.GetUtcNow();
        db.SignInTickets.Add(new SignInTicket
        {
            TokenHash = SignInTicketRules.Hash(ticket),
            Purpose = purpose,
            UserId = userId,
            Idp = idp,
            ProviderKey = providerKey,
            BindingHash = bindingHash,
            ReturnUrl = SignInTicketRules.IsAuthorizeReturnUrl(returnUrl) ? returnUrl! : string.Empty,
            CreatedAt = now,
            ExpiresAt = SignInTicketRules.ExpiresAt(now),
        });
        await db.SaveChangesAsync(cancellationToken);
        return ticket;
    }

    /// <summary>The stored ticket for a plain value, or <see langword="null"/> (malformed or unknown). Not tracked.</summary>
    public Task<SignInTicket?> FindAsync(string? ticket, CancellationToken cancellationToken) =>
        SignInTicketRules.IsWellFormed(ticket)
            ? db.SignInTickets.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == SignInTicketRules.Hash(ticket!), cancellationToken)
            : Task.FromResult<SignInTicket?>(null);

    /// <summary>Uses (burns) the ticket once; <see langword="false"/> when it was already used.</summary>
    public async Task<bool> UseAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await db.SignInTickets
            .Where(t => t.Id == id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), cancellationToken) == 1;
    }

    /// <summary>§4.125: a <c>link</c> ticket whose password was right: confirmed and used at once (it can't be redeemed
    /// again); <see langword="false"/> when it was used or expired meanwhile.</summary>
    public async Task<bool> ConfirmAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await db.SignInTickets
            .Where(t => t.Id == id && t.UsedAt == null && t.ExpiresAt > now && t.Purpose == SignInTicketPurposes.Link)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now).SetProperty(t => t.ConfirmedAt, now), cancellationToken) == 1;
    }

    /// <summary>
    /// §4.125 row 8: counts a wrong password on the Link page in one statement, and burns the ticket (sets <c>used_at</c>)
    /// when the count reaches <see cref="SignInTicketRules.MaxLinkPasswordAttempts"/>, so concurrent posts can't get more
    /// tries. Returns the count after this one, or <see langword="null"/> when the ticket was already used.
    /// </summary>
    public async Task<int?> RecordWrongPasswordAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var counts = await db.Database.SqlQuery<int>($"""
            UPDATE sign_in_tickets
            SET password_attempts = password_attempts + 1,
                used_at = CASE WHEN password_attempts + 1 >= {SignInTicketRules.MaxLinkPasswordAttempts} THEN {now} ELSE used_at END
            WHERE id = {id} AND used_at IS NULL
            RETURNING password_attempts AS "Value"
            """).ToListAsync(cancellationToken);
        return counts.Count == 1 ? counts[0] : null;
    }

    /// <summary>§4.125: deletes the tickets created before <paramref name="before"/>; returns how many.</summary>
    public Task<int> PruneAsync(DateTimeOffset before, CancellationToken cancellationToken) =>
        db.SignInTickets.Where(t => t.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
}

/// <summary>A "Continue with …" button as <c>api</c> writes it (<see cref="SignInProviderStore"/>).</summary>
public sealed record SignInProviderEntry(string Key, string DisplayName, string StartPath);

/// <summary>
/// FR-532, FR-537 (1.0.0, M109): the <c>sign_in_providers</c> table. <c>api</c> replaces the set whenever it may have
/// changed (start-up, an admin's Git-host change); <c>auth</c> lists the enabled ones for its Sign in page, GitHub first,
/// then the GitLab instances by name, then Bitbucket.
/// </summary>
public sealed class SignInProviderStore(TevrinDbContext db, TimeProvider time)
{
    /// <summary>Makes <paramref name="entries"/> the enabled providers; the others stay, disabled. Returns whether anything changed.</summary>
    public async Task<bool> ReplaceAsync(IReadOnlyList<SignInProviderEntry> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var now = time.GetUtcNow();
        var rows = await db.SignInProviders.ToListAsync(cancellationToken);
        var wanted = entries.GroupBy(e => e.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var changed = false;
        foreach (var row in rows)
        {
            if (wanted.Remove(row.Key, out var entry))
            {
                if (!row.Enabled || row.DisplayName != entry.DisplayName || row.StartPath != entry.StartPath)
                {
                    row.Enabled = true;
                    row.DisplayName = entry.DisplayName;
                    row.StartPath = entry.StartPath;
                    row.UpdatedAt = now;
                    changed = true;
                }
            }
            else if (row.Enabled)
            {
                row.Enabled = false;
                row.UpdatedAt = now;
                changed = true;
            }
        }

        foreach (var entry in wanted.Values)
        {
            db.SignInProviders.Add(new SignInProvider
            {
                Key = entry.Key,
                DisplayName = entry.DisplayName,
                StartPath = entry.StartPath,
                Enabled = true,
                UpdatedAt = now,
            });
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return changed;
    }

    /// <summary>The enabled providers in button order.</summary>
    public async Task<IReadOnlyList<SignInProviderEntry>> ListEnabledAsync(CancellationToken cancellationToken)
    {
        var rows = await db.SignInProviders.AsNoTracking().Where(p => p.Enabled).ToListAsync(cancellationToken);
        return [.. rows
            .OrderBy(p => Rank(p.Key))
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(p => new SignInProviderEntry(p.Key, p.DisplayName, p.StartPath))];
    }

    /// <summary>The enabled provider <paramref name="key"/>, or <see langword="null"/>.</summary>
    public async Task<SignInProviderEntry?> FindEnabledAsync(string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key) || key.Length > SignInProvider.KeyMaxLength)
        {
            return null;
        }

        var row = await db.SignInProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Key == key && p.Enabled, cancellationToken);
        return row is null ? null : new SignInProviderEntry(row.Key, row.DisplayName, row.StartPath);
    }

    private static int Rank(string key) =>
        key == SignInTicketRules.GitHubIdp ? 0 : key.StartsWith(SignInTicketRules.GitLabIdpPrefix, StringComparison.Ordinal) ? 1 : 2;
}

/// <summary>
/// FR-537, §4.125 (1.0.0, M109): adds a Git-host login to an account when its owner confirms a <c>link</c> ticket on
/// <c>auth</c>: <c>users.github_id</c> for GitHub, a <c>user_external_logins</c> row for GitLab (the idp's instance) and
/// Bitbucket (the one Bitbucket instance). Refuses (<see langword="false"/>) when the identity belongs to another account,
/// or the account already has another GitHub account. <c>api</c> saves the connection afterwards (link completion).
/// </summary>
public sealed class GitHostLoginLinker(TevrinDbContext db, TimeProvider time)
{
    public async Task<bool> AddLoginAsync(Guid userId, string idp, string providerKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(idp);
        ArgumentException.ThrowIfNullOrEmpty(providerKey);
        try
        {
            return SignInTicketRules.HostOf(idp) switch
            {
                "github" => await AddGitHubAsync(userId, providerKey, cancellationToken),
                "gitlab" => await AddExternalAsync(userId, ExternalLoginProvider.Gitlab, SignInTicketRules.GitLabInstanceOf(idp), providerKey, cancellationToken),
                "bitbucket" => await AddExternalAsync(userId, ExternalLoginProvider.Bitbucket, await BitbucketInstanceAsync(cancellationToken), providerKey, cancellationToken),
                _ => false,
            };
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Lost a race: the identity was linked to another account meanwhile.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task<bool> AddGitHubAsync(Guid userId, string githubId, CancellationToken cancellationToken)
    {
        if (await db.Users.AnyAsync(u => u.GithubId == githubId && u.Id != userId, cancellationToken))
        {
            return false;
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || (user.GithubId is not null && user.GithubId != githubId))
        {
            return false;
        }

        if (user.GithubId is null)
        {
            user.GithubId = githubId;
            await db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    private async Task<bool> AddExternalAsync(Guid userId, ExternalLoginProvider provider, Guid? instanceId, string externalUserId, CancellationToken cancellationToken)
    {
        if (instanceId is null)
        {
            return false;
        }

        var login = await db.UserExternalLogins.FirstOrDefaultAsync(
            l => l.Provider == provider && l.InstanceId == instanceId && l.ExternalUserId == externalUserId, cancellationToken);
        if (login is not null)
        {
            return login.UserId == userId;
        }

        // The login name comes with the connection: api's link completion sets it from the host's profile.
        db.UserExternalLogins.Add(new UserExternalLogin
        {
            UserId = userId,
            Provider = provider,
            InstanceId = instanceId,
            ExternalUserId = externalUserId,
            Login = externalUserId,
            CreatedAt = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private Task<Guid?> BitbucketInstanceAsync(CancellationToken cancellationToken) =>
        db.GitHostInstances.AsNoTracking()
            .Where(i => i.Kind == GitHostKind.Bitbucket)
            .OrderBy(i => i.Id)
            .Select(i => (Guid?)i.Id)
            .FirstOrDefaultAsync(cancellationToken);
}

public static class SignInTicketServiceCollectionExtensions
{
    /// <summary>FR-532, FR-537: the ticket and provider stores and the login linker, for both hosts.</summary>
    public static IServiceCollection AddTevrinSignInTickets(this IServiceCollection services)
    {
        services.AddScoped<SignInTicketStore>();
        services.AddScoped<SignInProviderStore>();
        services.AddScoped<GitHostLoginLinker>();
        return services;
    }
}
