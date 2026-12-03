using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Projects;

namespace Tevrin.Infrastructure.Persistence;

/// <summary>A new project's slug: 6 hex characters of the (random part of the) id; on the rare collision, 12 (FR-5).</summary>
public static class ProjectSlugs
{
    public static async Task<string> UniqueAsync(TevrinDbContext db, string name, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var slug = ProjectRules.Slug(name, id);
        return await db.Projects.AnyAsync(p => p.Slug == slug, cancellationToken)
            ? ProjectRules.Slug(name, id, ProjectRules.SlugLongSuffixLength)
            : slug;
    }
}
