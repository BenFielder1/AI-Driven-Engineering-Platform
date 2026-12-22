using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Common;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Analysis;

/// <summary>
/// FR-643, FR-644: the providers a project's Owners have a connection to that counts now (<see cref="StackConnections"/>: valid
/// and not expired), as wire names only: no id, account name or token leaves this class. A project whose repository is on GitHub
/// counts as connected to it, whichever credential it uses.
/// </summary>
public sealed class StackConnectionReader(TevrinDbContext db, TimeProvider time)
{
    public async Task<IReadOnlySet<string>> ConnectedAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var owners = db.ProjectMembers.Where(m => m.ProjectId == projectId && m.Role == ProjectRole.Owner).Select(m => m.UserId);
        var connected = new HashSet<string>(StringComparer.Ordinal);

        var platforms = await db.PlatformConnections.AsNoTracking()
            .Where(c => owners.Contains(c.UserId))
            .Select(c => new { c.Provider, c.Status, c.ExpiresAt })
            .ToListAsync(cancellationToken);
        connected.UnionWith(platforms.Where(c => StackConnections.Counts(c.Provider, c.Status, c.ExpiresAt, now)).Select(c => c.Provider.ToWire()));

        var git = await db.GitConnections.AsNoTracking()
            .Where(c => owners.Contains(c.UserId))
            .Select(c => new { c.Provider, c.Status, c.ExpiresAt, c.AccessExpiresAt, CanRefresh = c.RefreshTokenEncrypted != null })
            .ToListAsync(cancellationToken);
        connected.UnionWith(git.Where(c => StackConnections.Counts(c.Status, c.ExpiresAt, c.AccessExpiresAt, c.CanRefresh, now)).Select(c => c.Provider.ToWire()));

        var gitHub = await db.GitHubConnections.AsNoTracking()
            .Where(c => owners.Contains(c.UserId))
            .Select(c => new { c.Status, c.AccessExpiresAt, HasRefresh = c.RefreshTokenEncrypted != null, c.RefreshExpiresAt })
            .ToListAsync(cancellationToken);
        if (gitHub.Any(c => StackConnections.Counts(c.Status, c.AccessExpiresAt, c.HasRefresh, c.RefreshExpiresAt, now))
            || await db.ProjectGitSettings.AsNoTracking().AnyAsync(
                g => g.ProjectId == projectId && (g.Provider == GitProvider.GithubApp || g.Provider == GitProvider.GithubPat), cancellationToken))
        {
            connected.Add(StackConnections.GitHub);
        }

        return connected;
    }
}
