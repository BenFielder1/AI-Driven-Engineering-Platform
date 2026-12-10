namespace Tevrin.Platform.Domain.Packs;

/// <summary>
/// §4.108: what decides who may see a listing. <see cref="IsPublic"/> is its visibility; <see cref="IsListed"/> and
/// <see cref="IsWithdrawn"/> its status (neither: <c>unlisted</c>); <see cref="IsPublished"/> whether it has a version
/// to show (an official pack always has; a user pack needs a published version that isn't withdrawn).
/// </summary>
public sealed record ListingFacts(bool IsPublic, bool IsListed, bool IsWithdrawn, bool IsPublished);

/// <summary>§4.108: who is looking: an admin, a member (any role) of the pack's engine project, and their account email and
/// whether it is verified (FR-483).</summary>
public sealed record ListingViewer(bool IsAdmin, bool IsMember, string? Email, bool EmailVerified);

/// <summary>§4.108: why a viewer may see a listing, or <see cref="Hidden"/> (404 everywhere).</summary>
public enum ListingSight
{
    /// <summary>The viewer may not see it: 404 everywhere, including access requests.</summary>
    Hidden = 0,

    /// <summary>It is public.</summary>
    Public = 1,

    /// <summary>The viewer is a member of the pack's engine project.</summary>
    Member = 2,

    /// <summary>It is private and the viewer's verified email is on the invite list.</summary>
    Invited = 3,

    /// <summary>The viewer is an admin (and has no other reason).</summary>
    Admin = 4,
}

/// <summary>§4.108, FR-486: the outcome of an access request for a listing.</summary>
public enum ListingAccessDecision
{
    /// <summary>The scope is granted.</summary>
    Granted = 0,

    /// <summary>The listing is hidden from the app's owner: 404 <c>NOT_FOUND</c>.</summary>
    NotFound = 1,

    /// <summary>Visible but <c>unlisted</c>: 409 <c>PACK_NOT_LISTED</c>.</summary>
    NotListed = 2,
}

/// <summary>
/// §4.108, FR-482, FR-483, FR-485 (1.0.0, M101): who may see a listing, as one pure function used by the marketplace's
/// browse and detail and (M102) by access requests. A user may see a listing when it isn't withdrawn and: it is public;
/// or they are a member of the pack's engine project; or they are an admin; or it is private and their account's email
/// is verified and equals an invited address. Comparison is case-insensitive on the whole address after trimming, with
/// no sub-address or dot rewriting. A user pack with no available version has nothing to show and is hidden too.
/// </summary>
public static class ListingVisibilityRules
{
    /// <summary>§4.108: why <paramref name="viewer"/> may see the listing, or <see cref="ListingSight.Hidden"/>.</summary>
    /// <param name="listing">The listing's visibility and status.</param>
    /// <param name="viewer">Who is looking.</param>
    /// <param name="invited">The pack's invited addresses (only private listings use them).</param>
    public static ListingSight See(ListingFacts listing, ListingViewer viewer, IEnumerable<string> invited)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(invited);
        if (listing.IsWithdrawn || !listing.IsPublished)
        {
            return ListingSight.Hidden;
        }

        if (listing.IsPublic)
        {
            return ListingSight.Public;
        }

        if (viewer.IsMember)
        {
            return ListingSight.Member;
        }

        if (viewer.EmailVerified && invited.Any(address => EmailMatches(viewer.Email, address)))
        {
            return ListingSight.Invited;
        }

        return viewer.IsAdmin ? ListingSight.Admin : ListingSight.Hidden;
    }

    /// <summary>§4.108: whether an account email equals an invited address: case-insensitive on the whole address after
    /// trimming. <c>raj+dev@acme.test</c> doesn't match <c>raj@acme.test</c>, and dots aren't rewritten.</summary>
    public static bool EmailMatches(string? accountEmail, string? invited)
    {
        var account = NormalizeEmail(accountEmail);
        var address = NormalizeEmail(invited);
        return account.Length > 0 && string.Equals(account, address, StringComparison.Ordinal);
    }

    /// <summary>§4.108's one normalisation of an address: trimmed and lower-cased (invariant culture). Every comparison
    /// (in memory, and the value sent to the <c>citext</c> equality in SQL) uses it.</summary>
    public static string NormalizeEmail(string? email) => email?.Trim().ToLowerInvariant() ?? string.Empty;

    /// <summary>Compares addresses as <see cref="NormalizeEmail"/> does (deduplicating against the stored list).</summary>
    public static IEqualityComparer<string> EmailComparer { get; } = new NormalizedEmailComparer();

    private sealed class NormalizedEmailComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => string.Equals(NormalizeEmail(x), NormalizeEmail(y), StringComparison.Ordinal);

        public int GetHashCode(string obj) => StringComparer.Ordinal.GetHashCode(NormalizeEmail(obj));
    }

    /// <summary>FR-480, FR-485: browsing shows only <c>listed</c> listings the viewer may see; an <c>unlisted</c> one is
    /// reachable by direct link only.</summary>
    public static bool InBrowse(ListingFacts listing, ListingSight sight)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return sight != ListingSight.Hidden && listing.IsListed;
    }

    /// <summary>
    /// §4.108, FR-486: an access request by an app whose owner sees the listing as <paramref name="sight"/> succeeds when
    /// they may see it (as an invited or public viewer; membership or admin alone also counts) and it is <c>listed</c>.
    /// Hidden is 404; visible but not listed is 409 <c>PACK_NOT_LISTED</c>.
    /// </summary>
    public static ListingAccessDecision RequestAccess(ListingFacts listing, ListingSight sight)
    {
        ArgumentNullException.ThrowIfNull(listing);
        return sight == ListingSight.Hidden ? ListingAccessDecision.NotFound
            : listing.IsListed ? ListingAccessDecision.Granted
            : ListingAccessDecision.NotListed;
    }
}
