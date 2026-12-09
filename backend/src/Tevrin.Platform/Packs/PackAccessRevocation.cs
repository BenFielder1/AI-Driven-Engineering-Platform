using System.Reflection;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-481, FR-482, §4.108, §4.109 (1.0.0): what happens to apps' access when a pack is withdrawn, or when an app's owner
/// can no longer see the listing (an address leaves the invite list, the listing turns private): every affected <c>active</c> grant becomes <c>revoked</c> and its client loses the <c>scp:pack:&lt;slug&gt;</c>
/// permission, in the caller's transaction, which holds the pack row's lock. Restoring a withdrawn pack doesn't bring a
/// grant back: the app requests access again (FR-481). The implementation is <c>Access.PackAccessRevocation</c>.
/// </summary>
public interface IPackAccessRevocation
{
    /// <summary>FR-481: revokes every active grant of pack <paramref name="packId"/> (scope <paramref name="scope"/>) in the
    /// caller's unit of work; <paramref name="actor"/> is who withdrew it.</summary>
    Task RevokeAllAsync(Guid packId, string scope, string actor, CancellationToken cancellationToken);

    /// <summary>
    /// FR-482, §4.108, §4.109: every <c>active</c> grant of pack <paramref name="packId"/> whose app's owner may no longer
    /// see the listing becomes <c>revoked</c> (an app loses access whenever its owner loses sight: 404 everywhere). It first
    /// saves the caller's pending changes (the removed invite, the edited listing) in the caller's transaction, so the
    /// sight is decided on the new state. <paramref name="reason"/> is one of <see cref="AccessRevocationReasons"/>.
    /// </summary>
    Task RevokeHiddenAsync(Guid packId, string scope, string reason, string actor, CancellationToken cancellationToken);
}

/// <summary>The <c>reason</c> an <c>APP_ACCESS_CHANGED</c> revocation event records.</summary>
public static class AccessRevocationReasons
{
    /// <summary>The pack was withdrawn (FR-481).</summary>
    public const string Withdrawn = "withdrawn";

    /// <summary>An address left the private listing's invite list (FR-482).</summary>
    public const string Uninvited = "uninvited";

    /// <summary>The listing turned private (§4.108).</summary>
    public const string MadePrivate = "made_private";
}

/// <summary>FR-484: the product version official packs are published at (the assemblies' <c>Version</c>, e.g. 1.0.0).</summary>
public static class ProductVersion
{
    public static string Current { get; } = Read();

    private static string Read()
    {
        var informational = typeof(ProductVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        // Source Link appends "+<commit>"; the product version is the part before it.
        return informational?.Split('+')[0] is { Length: > 0 } version ? version : typeof(ProductVersion).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
