namespace Tevrin.Platform.Domain.Packs;

/// <summary>FR-485: the marketplace's filters (wire values <c>official</c>, <c>public</c>, <c>private_invited</c>).</summary>
public enum MarketplaceFilter
{
    /// <summary>The official packs.</summary>
    Official = 0,

    /// <summary>Public user packs.</summary>
    Public = 1,

    /// <summary>Private packs the viewer may see (invited, a member of the pack's project, or an admin).</summary>
    PrivateInvited = 2,
}

/// <summary>A listing as browsing sees it: whether it is official or public, its title, summary and tags.</summary>
public sealed record MarketplaceEntry(bool IsOfficial, bool IsPublic, string Title, string Summary, IReadOnlyList<string> Tags);

/// <summary>
/// FR-485 (1.0.0, M101): the marketplace's search and filters over the listings a viewer may see (§4.108 decides that
/// first). The search text matches, case-insensitively, a substring of the title or summary or a whole or partial tag;
/// the tag filter matches one tag exactly (tags are lower-case). Results are in title order, then slug.
/// </summary>
public static class MarketplaceSearch
{
    /// <summary>The longest search text.</summary>
    public const int SearchMaxLength = 200;

    /// <summary>The most results on one page.</summary>
    public const int MaxPageLimit = 100;

    /// <summary>Whether <paramref name="entry"/> matches the search text, the filter and the tag (each optional).</summary>
    public static bool Matches(MarketplaceEntry entry, string? search, MarketplaceFilter? filter, string? tag)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var matchesFilter = filter switch
        {
            MarketplaceFilter.Official => entry.IsOfficial,
            MarketplaceFilter.Public => entry.IsPublic && !entry.IsOfficial,
            MarketplaceFilter.PrivateInvited => !entry.IsPublic,
            _ => true,
        };
        if (!matchesFilter)
        {
            return false;
        }

        var wanted = tag?.Trim();
        if (!string.IsNullOrEmpty(wanted) && !entry.Tags.Contains(wanted, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var text = search?.Trim();
        return string.IsNullOrEmpty(text)
            || entry.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
            || entry.Summary.Contains(text, StringComparison.OrdinalIgnoreCase)
            || entry.Tags.Any(t => t.Contains(text, StringComparison.OrdinalIgnoreCase));
    }
}
