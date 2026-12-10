using System.ComponentModel.DataAnnotations;

namespace Tevrin.ConsumerApi.Configuration;

/// <summary>
/// FR-489, SPEC §9.5: how the consumer API validates access tokens (section <c>Auth</c>, shared names with the auth host).
/// Read once at start-up, before OpenIddict Validation is configured; <see cref="ConsumerConfigurationRules"/> decides
/// whether the host may start with them.
/// </summary>
public sealed class ConsumerAuthOptions
{
    public const string SectionName = "Auth";

    /// <summary><c>Auth:Issuer</c>: the auth host's public URL (<c>https://auth.tevrin.dev/</c>), exactly as the auth host
    /// is configured: tokens whose <c>iss</c> differs are refused. Required.</summary>
    public string? Issuer { get; set; }

    /// <summary><c>Auth:ConsumerAudience</c>: this API's resource (<c>https://api.tevrin.dev/</c>), the tokens' <c>aud</c>.
    /// Required.</summary>
    public string? ConsumerAudience { get; set; }

    /// <summary>
    /// <c>Auth:MetadataAddress</c> (optional): where the auth host's discovery document is fetched from, for the private
    /// network (<c>http://auth.railway.internal:8080/.well-known/openid-configuration</c>). Its key set is then fetched from
    /// the same origin. Defaults to the issuer's discovery URL (<c>{Issuer}.well-known/openid-configuration</c>).
    /// </summary>
    public string? MetadataAddress { get; set; }

    /// <summary><c>Auth:AllowLoopbackHttp</c> (default <see langword="false"/>), as on the auth host: outside Development and
    /// Testing, accept a plain-http issuer and audience on a loopback host (the Docker Desktop cluster).</summary>
    public bool AllowLoopbackHttp { get; set; }

    /// <summary><c>Auth:AllowHttpMetadata</c> (default <see langword="false"/>): outside Development and Testing, fetch the
    /// discovery document and keys over plain http from <see cref="MetadataAddress"/> (a private network the platform
    /// isolates, such as Railway's <c>*.railway.internal</c>). Opt-in; the public issuer still needs https.</summary>
    public bool AllowHttpMetadata { get; set; }
}

/// <summary>FR-495, §4.113, D-1.0.0-28: the consumer API's limits (section <c>Consumer:Limits</c>), validated at
/// start-up: the rate limit and the three run quotas (FR-492).</summary>
public sealed class ConsumerLimitOptions
{
    public const string SectionName = "Consumer:Limits";

    /// <summary><c>Consumer:Limits:RequestsPerMinute</c>: requests per client per minute across <c>/v1</c> (fixed window,
    /// §4.113: 120); over it, 429 <c>RATE_LIMITED</c> with <c>Retry-After</c>.</summary>
    [Range(1, 1_000_000)]
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary><c>Consumer:Limits:ActiveRunsPerApp</c>: runs an app may have active at once (§4.113: 10); another start is
    /// 429 <c>QUOTA_EXCEEDED</c> (<c>activeRuns</c>).</summary>
    [Range(1, 100_000)]
    public int ActiveRunsPerApp { get; set; } = 10;

    /// <summary><c>Consumer:Limits:RunStartsPerAppPerDay</c>: run starts per app per UTC day (§4.113: 1,000); over it 429
    /// <c>QUOTA_EXCEEDED</c> (<c>dailyRuns</c>) until midnight UTC.</summary>
    [Range(1, 10_000_000)]
    public int RunStartsPerAppPerDay { get; set; } = 1_000;

    /// <summary><c>Consumer:Limits:WorkspacesPerAppPerPack</c>: subjects (workspaces) per app and pack (§4.112: 10,000); a
    /// start for a new subject past it is 429 <c>QUOTA_EXCEEDED</c> (<c>workspaces</c>).</summary>
    [Range(1, 10_000_000)]
    public int WorkspacesPerAppPerPack { get; set; } = 10_000;

    /// <summary>The quotas as the run rules take them.</summary>
    public Tevrin.Platform.Domain.Runs.AppRunLimits RunLimits() => new(ActiveRunsPerApp, RunStartsPerAppPerDay, WorkspacesPerAppPerPack);
}
