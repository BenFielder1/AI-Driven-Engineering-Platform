using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>A pack secret's value for one call, with the hosts an Owner confirmed it may be sent to (FR-455, §4.122).</summary>
public sealed record PackSecretValue(string Value, IReadOnlyList<string> ConfirmedHosts)
{
    /// <summary>FR-524: the value is the publisher's (the pack's own secret).</summary>
    public const string PublisherSource = "publisher";

    /// <summary>FR-524: the value is the app's own (an app workspace's run, §4.122).</summary>
    public const string ConsumerSource = "consumer";

    /// <summary>FR-524 (1.0.0, M103): whose value this is, recorded on each call that sends it (never the value).</summary>
    public string Source { get; init; } = PublisherSource;
}

/// <summary>FR-524: the sources of the secrets a call sends, by name, as recorded on the call.</summary>
public static class PackSecretSources
{
    /// <summary>Each of <paramref name="names"/> that has a value, with whose value it is; <c>null</c> when none.</summary>
    public static IReadOnlyDictionary<string, string>? Of(IEnumerable<string> names, IReadOnlyDictionary<string, PackSecretValue> values)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(values);
        var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (values.TryGetValue(name, out var value))
            {
                sources[name] = value.Source;
            }
        }

        return sources.Count == 0 ? null : sources;
    }
}

/// <summary>
/// FR-455, §4.122 (1.0.0): a secret's value is sent only to hosts an Owner has confirmed. Setting a value confirms the hosts
/// of the pack's tools that use it then; the Owner may confirm or remove hosts later. A call that needs a secret with no
/// value, or whose value isn't confirmed for the request's host, is refused before sending with <c>SECRET_REQUIRED</c>.
/// Hosts compare case-insensitively, without a trailing dot.
/// </summary>
public static class PackSecretHosts
{
    /// <summary>The most hosts one secret may be confirmed for.</summary>
    public const int MaxHosts = 20;

    /// <summary>A host in its compared form: trimmed, lower-case, no trailing dot.</summary>
    public static string Normalise(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.Trim().TrimEnd('.').ToLowerInvariant();
    }

    /// <summary>The host a tool's URL template sends to, normalised, or <c>null</c> when the URL isn't valid.</summary>
    public static string? HostOf(string url) => HttpToolRules.ParseUrl(url).Url is { } parsed ? Normalise(parsed.Host) : null;

    /// <summary>The hosts of <paramref name="tools"/> whose headers name secret <paramref name="name"/>, sorted.</summary>
    public static IReadOnlyList<string> HostsUsing(IEnumerable<UserPackTool> tools, string name) => HostsUsing(PackSecretUses.Of(tools), name);

    /// <summary>FR-516: the hosts of the tools and data sources (<paramref name="uses"/>) that send secret
    /// <paramref name="name"/>, sorted.</summary>
    public static IReadOnlyList<string> HostsUsing(IEnumerable<PackSecretUse> uses, string name)
    {
        ArgumentNullException.ThrowIfNull(uses);
        return [.. uses
            .Where(u => u.Names.Contains(name, StringComparer.Ordinal))
            .Select(u => u.Host)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>The hosts the tools send <paramref name="name"/> to that aren't in <paramref name="confirmed"/>.</summary>
    public static IReadOnlyList<string> Unconfirmed(IEnumerable<UserPackTool> tools, string name, IEnumerable<string> confirmed) =>
        Unconfirmed(PackSecretUses.Of(tools), name, confirmed);

    /// <summary>FR-516: the hosts the tools and data sources send <paramref name="name"/> to that aren't in
    /// <paramref name="confirmed"/>.</summary>
    public static IReadOnlyList<string> Unconfirmed(IEnumerable<PackSecretUse> uses, string name, IEnumerable<string> confirmed)
    {
        var known = confirmed.Select(Normalise).ToHashSet(StringComparer.Ordinal);
        return [.. HostsUsing(uses, name).Where(h => !known.Contains(h))];
    }

    /// <summary>
    /// Why a call to <paramref name="host"/> may not use the secrets <paramref name="names"/> (the first secret with no value,
    /// or not confirmed for the host), or <c>null</c>. The message names the secret and host, never a value.
    /// </summary>
    public static string? Refusal(IEnumerable<string> names, string host, IReadOnlyDictionary<string, PackSecretValue> values)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(values);
        var target = Normalise(host);
        foreach (var name in names.Order(StringComparer.Ordinal))
        {
            if (!values.TryGetValue(name, out var value))
            {
                return $"The secret '{name}' has no value. An Owner sets it on the Secrets page.";
            }

            if (!value.ConfirmedHosts.Any(h => Normalise(h) == target))
            {
                return $"The secret '{name}' isn't confirmed for '{target}'. An Owner confirms the host on the Secrets page before the value is sent there.";
            }
        }

        return null;
    }

    /// <summary>FR-455: hosts an Owner confirms: at most 20 valid DNS names or IP addresses. Returns them normalised and sorted.</summary>
    public static Result<IReadOnlyList<string>> Check(IReadOnlyList<string>? hosts)
    {
        var list = (hosts ?? []).Select(h => Normalise(h ?? string.Empty)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (list.Count > MaxHosts)
        {
            return Result.Failure<IReadOnlyList<string>>(new DomainError(EngineErrorCodes.Validation, $"Confirm at most {MaxHosts} hosts.") { Field = "confirmedHosts" });
        }

        if (list.FirstOrDefault(h => h.Length is 0 or > 253 || Uri.CheckHostName(h) == UriHostNameType.Unknown) is { } bad)
        {
            return Result.Failure<IReadOnlyList<string>>(new DomainError(EngineErrorCodes.Validation, $"'{bad}' isn't a host name.") { Field = "confirmedHosts" });
        }

        return Result.Success<IReadOnlyList<string>>(list);
    }
}
