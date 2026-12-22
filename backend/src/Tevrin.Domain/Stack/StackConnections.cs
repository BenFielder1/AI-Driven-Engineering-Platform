using Tevrin.Domain.Deployments;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Stack;

/// <summary>FR-643: a provider a layer connects to: its wire name (<c>vercel</c>, <c>github</c>), display name and whether it is a
/// <c>platform</c> or a <c>git</c> connection. Nothing that identifies an account.</summary>
public sealed record StackConnectionProvider(string Id, string Name, string Kind);

/// <summary>
/// FR-643, §4.138: which connections count (<see cref="Counts(PlatformConnection, DateTimeOffset)"/>: valid and not expired) and
/// which provider each host and VCS option connects to. Pure.
/// </summary>
public static class StackConnections
{
    public const string PlatformKind = "platform";

    public const string GitKind = "git";

    public const string GitHub = "github";

    /// <summary>The deployment, database and Git providers the advisor may be told about, in the order it is told.</summary>
    public static IReadOnlyList<StackConnectionProvider> Providers { get; } =
    [
        Platform(PlatformProvider.Vercel, "Vercel"),
        Platform(PlatformProvider.Netlify, "Netlify"),
        Platform(PlatformProvider.Cloudflare, "Cloudflare"),
        Platform(PlatformProvider.Render, "Render"),
        Platform(PlatformProvider.Railway, "Railway"),
        Platform(PlatformProvider.Supabase, "Supabase"),
        new(GitHub, "GitHub", GitKind),
        new(GitHostKind.Gitlab.ToWire(), "GitLab", GitKind),
        new(GitHostKind.Bitbucket.ToWire(), "Bitbucket", GitKind),
    ];

    private static StackConnectionProvider Platform(PlatformProvider provider, string name) => new(provider.ToWire(), name, PlatformKind);

    /// <summary>The provider with the wire name <paramref name="id"/>, or <c>null</c> (e.g. an issue tracker).</summary>
    public static StackConnectionProvider? Find(string? id) => Providers.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// The provider <paramref name="option"/> of <paramref name="choice"/> connects to, or <c>null</c> when it needs none (None, an
    /// external database, a layer that isn't hosted). GitHub Pages uses the GitHub connection (FR-143).
    /// </summary>
    public static StackConnectionProvider? ProviderOf(string choice, string? option)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice switch
        {
            StackChoices.FrontendHost or StackChoices.BackendHost => DeploymentPlatforms.FromHostOption(option) is not { } host ? null
                : DeploymentPlatforms.ConnectionProvider(host) is { } platform ? Find(platform.ToWire())
                : Find(GitHub),
            StackChoices.DatabaseHost => option switch
            {
                StackIds.SupabaseHost => Find(PlatformProvider.Supabase.ToWire()),
                "render-postgres" => Find(PlatformProvider.Render.ToWire()),
                "railway-postgres" => Find(PlatformProvider.Railway.ToWire()),
                _ => null,
            },
            StackChoices.Vcs => option switch
            {
                StackPinning.GitHubVcs => Find(GitHub),
                StackPinning.GitLabVcs => Find(GitHostKind.Gitlab.ToWire()),
                StackPinning.BitbucketVcs => Find(GitHostKind.Bitbucket.ToWire()),
                _ => null,
            },
            _ => null,
        };
    }

    /// <summary>§4.138 rule 3: the state of <paramref name="option"/> given the <paramref name="connected"/> providers' wire names.</summary>
    public static StackConnectionState StateOf(string choice, string? option, IReadOnlySet<string> connected)
    {
        ArgumentNullException.ThrowIfNull(connected);
        return ProviderOf(choice, option) is not { } provider ? StackConnectionState.NotNeeded
            : connected.Contains(provider.Id) ? StackConnectionState.Connected
            : StackConnectionState.NeedsConnection;
    }

    /// <summary>Whether a platform connection counts: a deployment or database platform's, <c>valid</c>, and not past its expiry.</summary>
    public static bool Counts(PlatformConnection connection, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Counts(connection.Provider, connection.Status, connection.ExpiresAt, now);
    }

    /// <inheritdoc cref="Counts(PlatformConnection, DateTimeOffset)"/>
    public static bool Counts(PlatformProvider provider, PlatformConnectionStatus status, DateTimeOffset? expiresAt, DateTimeOffset now) =>
        Find(provider.ToWire()) is not null && status == PlatformConnectionStatus.Valid && !Past(expiresAt, now);

    /// <summary>Whether a GitLab or Bitbucket connection counts: <c>valid</c>, its token not expired, and an expired OAuth access
    /// token only with a refresh token to renew it.</summary>
    public static bool Counts(GitConnectionStatus status, DateTimeOffset? expiresAt, DateTimeOffset? accessExpiresAt, bool canRefresh, DateTimeOffset now) =>
        status == GitConnectionStatus.Valid && !Past(expiresAt, now) && (canRefresh || !Past(accessExpiresAt, now));

    /// <summary>Whether a GitHub connection counts: <c>valid</c>, with a live access token or a live refresh token.</summary>
    public static bool Counts(GitHubConnectionStatus status, DateTimeOffset? accessExpiresAt, bool hasRefreshToken, DateTimeOffset? refreshExpiresAt, DateTimeOffset now) =>
        status == GitHubConnectionStatus.Valid && (!Past(accessExpiresAt, now) || (hasRefreshToken && !Past(refreshExpiresAt, now)));

    private static bool Past(DateTimeOffset? at, DateTimeOffset now) => at is { } t && t <= now;

    /// <summary>FR-643: the advisor's input: the connected providers by name (<c>- Vercel (platform)</c>), or a line saying none.</summary>
    public static string PromptText(IReadOnlySet<string> connected)
    {
        ArgumentNullException.ThrowIfNull(connected);
        var lines = Providers.Where(p => connected.Contains(p.Id)).Select(p => $"- {p.Name} ({p.Kind})").ToList();
        return lines.Count == 0 ? "None." : string.Join('\n', lines);
    }
}
