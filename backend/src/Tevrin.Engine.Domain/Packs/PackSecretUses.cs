using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-455, FR-516, §4.120, §4.122 (1.0.0): one component's use of a pack's secrets: an HTTP tool (its URL's host and the
/// secrets its headers name) or a data source (its fixed <c>base</c> host and the secrets its headers name). Setting a
/// secret confirms the hosts of every use; the Secrets page lists the uses; readiness flags a used secret with no value.
/// </summary>
public sealed record PackSecretUse(PackComponentKind Kind, string Key, string? Host, IReadOnlyList<string> Names);

/// <summary>FR-455, FR-516: the secret uses of a user pack's tools and data sources.</summary>
public static class PackSecretUses
{
    /// <summary>The uses of <paramref name="tools"/> and of the data sources among <paramref name="rules"/> that parse (a
    /// rule that doesn't parse has a definition problem, which readiness reports, and uses nothing yet).</summary>
    public static IReadOnlyList<PackSecretUse> Of(IEnumerable<UserPackTool> tools, IEnumerable<UserPackRule>? rules = null)
    {
        ArgumentNullException.ThrowIfNull(tools);
        var uses = tools.Select(t => new PackSecretUse(PackComponentKind.Tool, t.Key, PackSecretHosts.HostOf(t.Url), t.SecretNames)).ToList();
        foreach (var rule in (rules ?? []).Where(r => r.Type == UserPackRuleType.Fetch))
        {
            if (RuleParser.Parse(rule.Key, rule.Type, rule.Definition).Rule is FetchRule fetch)
            {
                // FR-619: one use per host it reaches with the secrets it sends there.
                uses.AddRange(fetch.Hosts.Where(h => h.Secrets.Count > 0).Select(h => new PackSecretUse(PackComponentKind.Rule, fetch.Key, h.Host, h.Secrets)));
            }
        }

        return uses;
    }

    /// <summary>Every secret name <paramref name="uses"/> name, distinct, sorted.</summary>
    public static IReadOnlyList<string> Names(IEnumerable<PackSecretUse> uses) =>
        [.. uses.SelectMany(u => u.Names).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The keys of the components that use secret <paramref name="name"/>, sorted.</summary>
    public static IReadOnlyList<string> UsedBy(IEnumerable<PackSecretUse> uses, string name) =>
        [.. uses.Where(u => u.Names.Contains(name, StringComparer.Ordinal)).Select(u => u.Key).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
