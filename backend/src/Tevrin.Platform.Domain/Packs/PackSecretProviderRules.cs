using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>
/// FR-522, §4.122, D-1.0.0-54 (1.0.0): who may provide a pack secret. A secret used as a data source's <c>base</c>
/// (<c>secret("NAME")</c>) must be <see cref="UserPackSecretProvider.Publisher"/>, so a consumer can't redirect a pack's
/// requests: setting it to <c>either</c> or <c>consumer</c> is 409 <c>CONFLICT</c>. Today only an official pack's data
/// source may take its base from a secret, so for a user pack this guards stored definitions that predate that rule.
/// </summary>
public static class PackSecretProviderRules
{
    public const string Field = "providedBy";

    /// <summary><c>null</c> when secret <paramref name="name"/> may be provided by <paramref name="provider"/>, else 409
    /// <c>CONFLICT</c> naming the data sources whose base it is. <paramref name="rules"/> are the pack's rules (only
    /// <c>fetch</c> rules are read; one whose definition isn't JSON names no base).</summary>
    public static DomainError? Check(string name, UserPackSecretProvider provider, IEnumerable<UserPackRule> rules)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(rules);
        if (provider == UserPackSecretProvider.Publisher)
        {
            return null;
        }

        var bases = rules
            .Where(r => r.Type == UserPackRuleType.Fetch && string.Equals(BaseSecretOf(r.Definition), name, StringComparison.Ordinal))
            .Select(r => r.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        return bases.Count == 0
            ? null
            : new DomainError(
                EngineErrorCodes.Conflict,
                $"'{name}' is the base URL of {string.Join(", ", bases)}, so only the publisher can provide it.")
            { Field = Field, Details = bases };
    }

    /// <summary>The secret a data source's <c>base</c> names (<c>secret("NAME")</c>), or <c>null</c>.</summary>
    public static string? BaseSecretOf(string definitionJson)
    {
        ArgumentNullException.ThrowIfNull(definitionJson);
        try
        {
            using var document = JsonDocument.Parse(definitionJson);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("base", out var value)
                && value.ValueKind == JsonValueKind.String
                    ? RuleParser.SecretOf(value.GetString()!.Trim())
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
