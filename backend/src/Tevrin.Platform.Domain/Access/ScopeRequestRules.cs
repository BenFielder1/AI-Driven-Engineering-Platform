namespace Tevrin.Platform.Domain.Access;

/// <summary>
/// FR-470, §4.109, §4.110 (pure): which scopes a client may request at the token endpoint. Each pack has one scope,
/// <c>pack:&lt;slug&gt;</c>; a client may have a scope when the scope exists and the client holds its
/// <c>scp:pack:&lt;slug&gt;</c> permission (only an <c>active</c> grant carries it). One scope that fails fails the whole
/// request, and an unknown scope fails exactly like one the client lacks (<see cref="InvalidScopeDescription"/>), so a
/// private pack's existence doesn't leak. A request with no scope is allowed and gets no pack scope.
/// </summary>
public static class ScopeRequestRules
{
    /// <summary>The prefix of every pack scope.</summary>
    public const string PackScopePrefix = "pack:";

    /// <summary>OpenIddict's prefix of a scope permission (<c>scp:pack:acme-triage</c>).</summary>
    public const string ScopePermissionPrefix = "scp:";

    /// <summary>The one <c>error_description</c> of every <c>invalid_scope</c> answer.</summary>
    public const string InvalidScopeDescription = "The requested scope is invalid, unknown or not permitted for this client.";

    /// <summary>The scope of the pack <paramref name="slug"/> (§4.109).</summary>
    public static string PackScope(string slug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        return PackScopePrefix + slug;
    }

    /// <summary>The permission that lets a client request <paramref name="scope"/>.</summary>
    public static string ScopePermission(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        return ScopePermissionPrefix + scope;
    }

    /// <summary>Whether <paramref name="scope"/> is a pack scope (<c>pack:</c> and a non-empty slug).</summary>
    public static bool IsPackScope(string scope) =>
        scope.StartsWith(PackScopePrefix, StringComparison.Ordinal) && scope.Length > PackScopePrefix.Length;

    /// <summary>
    /// Whether every one of <paramref name="requested"/> may be issued: it is a pack scope, it exists
    /// (<paramref name="knownScopes"/>) and the client holds its permission (<paramref name="clientPermissions"/>).
    /// No scope at all is allowed.
    /// </summary>
    public static bool IsAllowed(IEnumerable<string> requested, IReadOnlySet<string> knownScopes, IEnumerable<string> clientPermissions)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(knownScopes);
        ArgumentNullException.ThrowIfNull(clientPermissions);
        var permissions = clientPermissions.ToHashSet(StringComparer.Ordinal);
        return requested.All(scope =>
            IsPackScope(scope) && knownScopes.Contains(scope) && permissions.Contains(ScopePermission(scope)));
    }
}
