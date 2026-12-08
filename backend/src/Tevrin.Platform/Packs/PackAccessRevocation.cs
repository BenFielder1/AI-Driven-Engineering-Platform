using System.Reflection;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-481, §4.109 (1.0.0): what happens to apps' access when a pack is withdrawn: every <c>active</c> grant becomes
/// <c>revoked</c> and its client loses the <c>scp:pack:&lt;slug&gt;</c> permission, in the withdraw's transaction (the
/// caller saves). Grants arrive with M102, which replaces <see cref="NoPackAccessRevocation"/>; until then no app holds
/// access, so there is nothing to revoke.
/// </summary>
public interface IPackAccessRevocation
{
    /// <summary>Revokes every app's access to pack <paramref name="packId"/> (scope <paramref name="scope"/>) in the
    /// caller's unit of work.</summary>
    Task RevokeAllAsync(Guid packId, string scope, CancellationToken cancellationToken);
}

/// <summary>The M101 seam: no grants exist yet (M102 registers the real revocation).</summary>
public sealed class NoPackAccessRevocation : IPackAccessRevocation
{
    public Task RevokeAllAsync(Guid packId, string scope, CancellationToken cancellationToken) => Task.CompletedTask;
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
