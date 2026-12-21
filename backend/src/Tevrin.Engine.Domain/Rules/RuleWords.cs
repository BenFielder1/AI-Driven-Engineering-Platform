using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>FR-626 (1.1.0): a rule in words, for the Pack page: plain sentences, and the hosts a data source reaches.</summary>
public sealed record RuleInWords(IReadOnlyList<string> Sentences, IReadOnlyList<string> Hosts);

/// <summary>
/// FR-626 (1.1.0): describes a rule in words from its definition, for the Pack page and the listing preview. Pure. A check
/// rule lists each check by its kind (the catalogue's name, <see cref="CheckKinds"/>) and its message as written; a
/// computation names what it works out, when it fails or waits and the outcomes it records; a data source names its hosts
/// (a base from a secret is "a host the operator sets"); a template rule says what it writes. The definition is read as an
/// official rule's (<see cref="RuleOrigin.Official"/>), so every field an official pack may use is described; whether the
/// rule is valid is the builder's diagnostics, not this. A definition that doesn't parse is one sentence saying so.
/// </summary>
public static class RuleWords
{
    /// <summary>The host shown for a data source whose base comes from a secret.</summary>
    public const string SecretHost = "a host the operator sets";

    public static RuleInWords Describe(string key, UserPackRuleType type, string definition)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(definition);
        RuleParseResult parsed;
        try
        {
            parsed = RuleParser.Parse(key, type, definition, RuleOrigin.Official);
        }
        catch (System.Text.Json.JsonException)
        {
            parsed = new RuleParseResult(null, []);
        }

        return parsed.Rule switch
        {
            CheckRule check => new([$"Checks {Count(check.Checks.Count, "thing")}; each one that fails is a finding.", .. check.Checks.Select(Check)], []),
            ComputeRule compute => new(Compute(compute), []),
            FetchRule fetch => Fetch(fetch),
            RenderRule render => new([render.Format == RenderFormat.Markdown ? "Writes a Markdown document from a template." : "Writes a text document from a template."], []),
            _ => new(["The rule's definition has problems; open it in the builder to see them."], []),
        };
    }

    private static string Check(CheckDefinition check) => $"{CheckKinds.Of(check.Kind).Name}: {check.Message.Source}";

    private static List<string> Compute(ComputeRule rule)
    {
        var words = new List<string>
        {
            rule.Output?.Value is RuleOutputMap map && map.Entries.Count > 0
                ? $"Works out {string.Join(", ", map.Entries.Select(e => e.Name))}."
                : rule.Output is null ? "Works out values for the run." : "Works out its output.",
        };
        if (rule.FailWhen is { } failure)
        {
            words.Add($"Fails the stage when: {failure.Message.Source}");
        }

        if (rule.WaitWhen is not null)
        {
            words.Add("Waits and asks again while its condition holds.");
        }

        if (rule.Outcomes.Count > 0)
        {
            words.Add($"Records {string.Join(", ", rule.Outcomes.Select(o => o.Metric))}.");
        }

        return words;
    }

    private static RuleInWords Fetch(FetchRule rule)
    {
        var hosts = rule.Hosts.Select(h => h.Host ?? SecretHost).Distinct(StringComparer.Ordinal).ToList();
        var words = new List<string> { $"Reads data from {string.Join(", ", hosts)} ({Count(rule.Requests.Count, "request")})." };
        words.AddRange(rule.FailWhen.Select(f => $"Fails the stage when: {f.Message.Source}"));
        return new RuleInWords(words, hosts);
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
