using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Domain.Projects;

/// <summary>FR-441, FR-451: a row of the <c>packs</c> table as the catalogue needs it (official packs: the slug is the engine pack id).</summary>
public sealed record PackCatalogRow(Guid Id, string Slug, string Title);

/// <summary>FR-441, FR-451: a pipeline the engine registered, with the id of the pack that registered it.</summary>
public sealed record RegisteredPipeline(string PackId, string PipelineId, string Title);

/// <summary>FR-441, FR-451: a pack offered to a new engine project, with the pipelines it can start.</summary>
public sealed record PackCatalogEntry(Guid Id, string Slug, string Title, IReadOnlyList<RegisteredPipeline> Pipelines);

/// <summary>
/// FR-441, FR-451 (1.0.0): the packs a new engine project can be bound to (<c>GET /api/packs</c>). Each pack row is
/// matched to the pipelines its engine pack registered. The host's SDLC pack is never offered (its pipeline runs only on
/// SDLC projects, FR-443), and a row no registered pack matches is still listed, with no pipelines.
/// </summary>
public static class OfficialPackCatalog
{
    /// <summary>
    /// The packs ordered by title (then slug), each with its registered pipelines in registry order. Pack ids match
    /// case-insensitively, as the <c>packs.slug</c> column does.
    /// </summary>
    public static IReadOnlyList<PackCatalogEntry> Build(IEnumerable<PackCatalogRow> packs, IEnumerable<RegisteredPipeline> pipelines, string sdlcPackId)
    {
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentException.ThrowIfNullOrEmpty(sdlcPackId);
        var byPack = pipelines
            .Where(p => !string.Equals(p.PackId, sdlcPackId, StringComparison.OrdinalIgnoreCase))
            .ToLookup(p => p.PackId, StringComparer.OrdinalIgnoreCase);
        return [.. packs
            .Where(p => !string.Equals(p.Slug, sdlcPackId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Slug, StringComparer.Ordinal)
            .Select(p => new PackCatalogEntry(p.Id, p.Slug, p.Title, [.. byPack[p.Slug]]))];
    }
}

/// <summary>FR-445: pending gates of one project, grouped by what they belong to (a release version, a pipeline run, or both).</summary>
public sealed record PendingGateGroup(Guid ProjectId, bool OnReleaseVersion, bool OnPipelineRun, int Count);

/// <summary>
/// FR-445, §7.2 (1.0.0): a project's pending-gate count, as the projects-list KPI row counts it. An SDLC project's gates
/// belong to a release version; an engine (or app) project's to its pipeline runs.
/// </summary>
public static class ProjectPendingGates
{
    /// <summary>The pending gates of a project of <paramref name="kind"/> among <paramref name="groups"/> (its own groups).</summary>
    public static int Count(ProjectKind kind, IEnumerable<PendingGateGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        return groups.Where(g => kind == ProjectKind.Sdlc ? g.OnReleaseVersion : g.OnPipelineRun).Sum(g => g.Count);
    }
}
