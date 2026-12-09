namespace Tevrin.ConsumerApi.Configuration;

/// <summary>A setting that stops the consumer API: the configuration <paramref name="Key"/> and why. Never holds a value.</summary>
public sealed record ConsumerConfigurationProblem(string Key, string Message)
{
    /// <summary>The one log line the host writes per problem before it exits.</summary>
    public string LogLine => $"The consumer API won't start: {Key} {Message}";
}

/// <summary>What the consumer API validates tokens with, once the settings are accepted.</summary>
public sealed record ConsumerTokenSettings(Uri Issuer, string Audience, Uri MetadataAddress);

/// <summary>
/// FR-489 (pure): whether the consumer API may start with its <c>Auth</c> settings, and what it validates tokens with. The
/// issuer and the consumer audience are always required, as on the auth host (M99). Development and Testing (the dev loop,
/// E2E and integration tests) may use plain http; elsewhere the issuer and audience need https (or a loopback host with
/// <c>Auth:AllowLoopbackHttp</c>), and the metadata address needs https unless <c>Auth:AllowHttpMetadata</c> is on (a
/// private network) or it is a loopback host with <c>Auth:AllowLoopbackHttp</c>.
/// </summary>
public static class ConsumerConfigurationRules
{
    public const string IssuerKey = "Auth:Issuer";
    public const string ConsumerAudienceKey = "Auth:ConsumerAudience";
    public const string MetadataAddressKey = "Auth:MetadataAddress";
    public const string AllowLoopbackHttpKey = "Auth:AllowLoopbackHttp";
    public const string AllowHttpMetadataKey = "Auth:AllowHttpMetadata";

    /// <summary>The discovery document's path under the issuer (OpenID Connect Discovery §4).</summary>
    public const string DiscoveryPath = ".well-known/openid-configuration";

    /// <summary>Development and Testing may serve and fetch plain http; every other environment is production.</summary>
    public static bool IsDevelopmentEnvironment(string environmentName) =>
        string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)
        || string.Equals(environmentName, "Testing", StringComparison.OrdinalIgnoreCase);

    /// <summary>The problems that stop the host, in the order of the keys above; empty when it may start.</summary>
    public static IReadOnlyList<ConsumerConfigurationProblem> Check(ConsumerAuthOptions options, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(options);
        var development = IsDevelopmentEnvironment(environmentName);
        var loopbackHttp = !development && options.AllowLoopbackHttp;
        var problems = new List<ConsumerConfigurationProblem>();

        if (UrlProblem(options.Issuer, requireHttps: !development, allowAnyHttp: false, loopbackHttp) is { } issuer)
        {
            problems.Add(new(IssuerKey, issuer));
        }

        if (UrlProblem(options.ConsumerAudience, requireHttps: !development, allowAnyHttp: false, loopbackHttp) is { } audience)
        {
            problems.Add(new(ConsumerAudienceKey, audience));
        }

        if (!string.IsNullOrWhiteSpace(options.MetadataAddress)
            && UrlProblem(options.MetadataAddress, requireHttps: !development, allowAnyHttp: options.AllowHttpMetadata, loopbackHttp) is { } metadata)
        {
            problems.Add(new(MetadataAddressKey, metadata));
        }

        return problems;
    }

    /// <summary>The issuer, audience and metadata address, when <see cref="Check"/> found no problem; else <c>null</c>.</summary>
    public static ConsumerTokenSettings? Settings(ConsumerAuthOptions options, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (Check(options, environmentName).Count > 0)
        {
            return null;
        }

        var issuer = new Uri(options.Issuer!, UriKind.Absolute);
        var metadata = string.IsNullOrWhiteSpace(options.MetadataAddress)
            ? DiscoveryUri(issuer)
            : new Uri(options.MetadataAddress, UriKind.Absolute);
        return new ConsumerTokenSettings(issuer, options.ConsumerAudience!, metadata);
    }

    /// <summary>The issuer's discovery URL: <c>https://auth.tevrin.dev/.well-known/openid-configuration</c>.</summary>
    public static Uri DiscoveryUri(Uri issuer)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        return new Uri(issuer.AbsoluteUri.TrimEnd('/') + "/" + DiscoveryPath, UriKind.Absolute);
    }

    /// <summary>FR-496: the token URL the contract names: <c>{Auth:Issuer}connect/token</c>.</summary>
    public static Uri TokenUri(Uri issuer)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        return new Uri(issuer.AbsoluteUri.TrimEnd('/') + "/connect/token", UriKind.Absolute);
    }

    /// <summary>
    /// FR-489: where the key set is fetched from. The discovery document names <c>jwks_uri</c> under the public issuer;
    /// when the metadata comes from another origin (the private network), a request to the issuer's origin goes to the
    /// metadata address's origin instead, path unchanged. Any other URI is left alone.
    /// </summary>
    public static Uri Backchannel(Uri remote, ConsumerTokenSettings settings)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(settings);
        var issuer = settings.Issuer;
        var metadata = settings.MetadataAddress;
        var sameOrigin = string.Equals(remote.Scheme, issuer.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(remote.Host, issuer.Host, StringComparison.OrdinalIgnoreCase)
            && remote.Port == issuer.Port;
        if (!sameOrigin || (string.Equals(issuer.Host, metadata.Host, StringComparison.OrdinalIgnoreCase) && issuer.Port == metadata.Port && issuer.Scheme == metadata.Scheme))
        {
            return remote;
        }

        return new UriBuilder(remote) { Scheme = metadata.Scheme, Host = metadata.Host, Port = metadata.Port }.Uri;
    }

    private static string? UrlProblem(string? value, bool requireHttps, bool allowAnyHttp, bool loopbackHttp)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "is required: set it to the public URL (https://…/).";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return "must be an absolute http or https URL.";
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return "must not have a query or a fragment.";
        }

        return requireHttps && uri.Scheme != Uri.UriSchemeHttps && !allowAnyHttp && !(loopbackHttp && uri.IsLoopback)
            ? "must be an https URL outside Development (plain http only on a loopback host with " + AllowLoopbackHttpKey + "=true; "
                + MetadataAddressKey + " also with " + AllowHttpMetadataKey + "=true)."
            : null;
    }
}
