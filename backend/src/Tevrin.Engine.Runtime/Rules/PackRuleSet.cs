using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Rules;

/// <summary>
/// FR-513 (1.0.0): one pack's rules, parsed: the valid ones by key, and the ones that don't parse (key, or file name when
/// the key can't be read → the first diagnostic). A registered pack's come from its rule files
/// (<see cref="PackRegistration.Rules"/>, <c>.rule.yaml</c>); a user pack's from its snapshot or content
/// (<see cref="UserPackRule"/>, definition JSON). A rule file's <c>examples</c> are run when it loads
/// (<see cref="RuleValidation.Validate"/>): one that fails makes the rule invalid (<c>RULE_EXAMPLE_FAILED</c>).
/// <see cref="FileErrors"/> are each invalid rule file's problems, so the registry fails as for an invalid definition.
/// </summary>
public sealed record PackRuleSet(IReadOnlyDictionary<string, RuleDefinition> Rules, IReadOnlyDictionary<string, string> Invalid)
{
    /// <summary>The problems of the rule files that didn't load, by file name (empty for a user pack's rules).</summary>
    public IReadOnlyList<(string File, DefinitionError Error)> FileErrors { get; init; } = [];

    public static PackRuleSet Empty { get; } = new(
        new Dictionary<string, RuleDefinition>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>The rule <paramref name="key"/>, or <c>null</c>.</summary>
    public RuleDefinition? Find(string key) => Rules.GetValueOrDefault(key);

    /// <summary>Rule files (YAML), as a pack registers them.</summary>
    public static PackRuleSet Load(IEnumerable<PackDefinitionSource> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var (rules, invalid) = Lists();
        var errors = new List<(string, DefinitionError)>();
        foreach (var file in files)
        {
            var (json, problem) = PackYaml.Read(file.Yaml);
            if (json is not { } document)
            {
                invalid[file.Name] = problem ?? "The rule file isn't YAML.";
                errors.Add((file.Name, new DefinitionError(DefinitionErrorCodes.Parse, string.Empty, invalid[file.Name])));
                continue;
            }

            var (rule, parsed) = RuleDocument.Parse(document, RuleOrigin.Official); // FR-517: official fields allowed
            if (rule is not null && parsed.IsValid && rule.Examples is not null)
            {
                // The rule's examples are its tests: a pack whose rule fails one doesn't load.
                var validated = RuleValidation.Validate(rule.Key, rule.Type, rule.Definition, rule.Examples, CancellationToken.None, RuleOrigin.Official);
                parsed = new RuleParseResult(validated.Rule, validated.Diagnostics);
            }

            var key = rule?.Key ?? (document.TryGetProperty("key", out var k) && k.ValueKind == System.Text.Json.JsonValueKind.String ? k.GetString() : null) ?? file.Name;
            Add(rules, invalid, key, parsed);
            if (invalid.ContainsKey(key) && !errors.Any(e => e.Item1 == file.Name))
            {
                errors.AddRange(parsed.Diagnostics.Count > 0
                    ? parsed.Diagnostics.Select(d => (file.Name, new DefinitionError(d.Code, d.Path, d.Message)))
                    : [(file.Name, new DefinitionError(DefinitionErrorCodes.DuplicateId, "key", invalid[key]))]);
            }
        }

        return new PackRuleSet(rules, invalid) { FileErrors = errors };
    }

    /// <summary>A user pack's rules (each definition is JSON). FR-624: those in <paramref name="official"/> (a project
    /// copy's kept official data sources) are read as the official pack's, with its official-only fields.</summary>
    public static PackRuleSet From(IEnumerable<UserPackRule> rules, IReadOnlyCollection<string>? official = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var (valid, invalid) = Lists();
        foreach (var rule in rules)
        {
            var origin = official is not null && official.Contains(rule.Key) ? RuleOrigin.Official : RuleOrigin.User;
            Add(valid, invalid, rule.Key, RuleParser.Parse(rule.Key, rule.Type, rule.Definition, origin));
        }

        return new PackRuleSet(valid, invalid);
    }

    private static (Dictionary<string, RuleDefinition>, Dictionary<string, string>) Lists() =>
        (new Dictionary<string, RuleDefinition>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));

    private static void Add(Dictionary<string, RuleDefinition> rules, Dictionary<string, string> invalid, string key, RuleParseResult parsed)
    {
        if (parsed is { IsValid: true, Rule: { } rule } && !rules.ContainsKey(key) && !invalid.ContainsKey(key))
        {
            rules[key] = rule;
        }
        else
        {
            rules.Remove(key);
            invalid[key] = parsed.Diagnostics.Count > 0 ? parsed.Diagnostics[0].ToString() : $"Rule '{key}' is defined more than once.";
        }
    }
}
