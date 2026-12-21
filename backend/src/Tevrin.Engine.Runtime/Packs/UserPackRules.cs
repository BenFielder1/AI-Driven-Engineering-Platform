using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-513, FR-514: a problem with one rule of a user pack: the rule's key, then the rule diagnostic (its code, its
/// path in the rule, the message and, for a formula, the position in it).</summary>
public sealed record UserPackRuleDiagnostic(string Rule, string Code, string Path, string Message, int? Position = null)
{
    public override string ToString() =>
        Position is { } p
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Code} at rules.{Rule}:{Path} (at {p}): {Message}")
            : $"{Code} at rules.{Rule}:{Path}: {Message}";
}

/// <summary>
/// FR-513, FR-514 (1.0.0 M94): a user pack's rules as the builder and the compiler see them. <see cref="Diagnostics(UserPackRule, CancellationToken)"/> is
/// <see cref="RuleValidation.Validate"/> on a stored rule: its definition's problems, then each example that fails
/// (<c>RULE_EXAMPLE_FAILED</c>). A rule's examples run on every validation (§4.105), so the results are cached by the rule's
/// content (a bounded LRU): the pack's readiness, its rule list and a draft run's compile all ask. <see cref="Check(string, string?, UserPackRuleType, string?, string?, CancellationToken)"/> is
/// what a save (editor or import) needs: every definition problem is <c>VALIDATION</c>, but a failing example is kept and
/// reported, so the pack can't run or be published until the rule and its examples agree.
/// </summary>
public static class UserPackRules
{
    /// <summary>What one cached result is charged: a rule's diagnostics are a short list, whatever the rule's size, so the
    /// cache holds about 16,000 rules' results and a large rule can't evict the rest (M94 review).</summary>
    private const long EntryCost = 256;

    /// <summary>The cache's budget, in <see cref="EntryCost"/> units.</summary>
    private const long CacheBudget = 16_384 * EntryCost;

    private static readonly SizedLruCache<string, IReadOnlyList<RuleDiagnostic>> Cache = new(CacheBudget, StringComparer.Ordinal);

    /// <summary>The diagnostics of <paramref name="rule"/>: its definition's, then its failing examples'. A cancelled
    /// validation throws and isn't cached.</summary>
    public static IReadOnlyList<RuleDiagnostic> Diagnostics(UserPackRule rule, CancellationToken cancellationToken = default) =>
        Diagnostics(rule, RuleOrigin.User, cancellationToken);

    /// <summary>As <see cref="Diagnostics(UserPackRule, CancellationToken)"/>, read with <paramref name="origin"/> (FR-624: a
    /// project copy's kept official data source is read as the official pack's).</summary>
    public static IReadOnlyList<RuleDiagnostic> Diagnostics(UserPackRule rule, RuleOrigin origin, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var key = CacheKey(rule, origin);
        if (Cache.TryGet(key, out var cached))
        {
            return cached;
        }

        IReadOnlyList<RuleDiagnostic> diagnostics = RuleValidation.Validate(rule.Key, rule.Type, rule.Definition, rule.Examples, cancellationToken, origin).Diagnostics;
        cancellationToken.ThrowIfCancellationRequested();
        return Cache.GetOrAdd(key, diagnostics, EntryCost);
    }

    /// <summary>Every rule's diagnostics, rules in key order.</summary>
    public static IReadOnlyList<UserPackRuleDiagnostic> DiagnosticsOf(UserPackContent content, CancellationToken cancellationToken = default) =>
        DiagnosticsOf(content, null, cancellationToken);

    /// <summary>As <see cref="DiagnosticsOf(UserPackContent, CancellationToken)"/>; FR-624: a rule <paramref name="official"/>
    /// keeps as its origin's data source is read as the official pack's.</summary>
    public static IReadOnlyList<UserPackRuleDiagnostic> DiagnosticsOf(
        UserPackContent content, OfficialPackNames? official, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return [.. content.Rules.OrderBy(r => r.Key, StringComparer.Ordinal)
            .SelectMany(r => Diagnostics(r, official?.OriginOf(r.Key, r.Type, r.Definition) ?? RuleOrigin.User, cancellationToken).Select(d => new UserPackRuleDiagnostic(r.Key, d.Code, d.Path, d.Message, d.Position)))];
    }

    /// <summary>
    /// FR-513, §4.103: what a rule must be to be saved, from the editor or an import: a title; a definition that is a JSON
    /// object and an examples list that is a JSON array, both storable as <c>jsonb</c>; at most 20 checks and 20 examples
    /// and examples of at most 256 KB in all (<c>LIMIT_EXCEEDED</c>, alone); and no definition diagnostic (each a <c>VALIDATION</c> error at
    /// <see cref="FieldOf"/>, with its code and position in the message). A failing example isn't a problem here.
    /// </summary>
    public static IReadOnlyList<DomainError> Check(
        string key, string? title, UserPackRuleType type, string? definition, string? examples, CancellationToken cancellationToken = default) =>
        Check(key, title, type, definition, examples, null, cancellationToken);

    /// <summary>As <see cref="Check(string, string?, UserPackRuleType, string?, string?, CancellationToken)"/>; FR-624: a
    /// rule <paramref name="official"/> keeps as its origin's data source, unchanged, is read as the official pack's.</summary>
    public static IReadOnlyList<DomainError> Check(
        string key, string? title, UserPackRuleType type, string? definition, string? examples, OfficialPackNames? official,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if ((UserPackEdits.CheckTitle(title, UserPackComponentChecks.TitleMaxLength) ?? UserPackEdits.CheckText(("title", title))) is { } badTitle)
        {
            return [badTitle];
        }

        if (definition is null || Kind(definition) != JsonValueKind.Object)
        {
            return [Invalid("definition", "The definition is a JSON object: { inputs, checks }.")];
        }

        if (examples is not null && Kind(examples) != JsonValueKind.Array)
        {
            return [Invalid("examples", "The examples are a JSON list: [{ name, inputs, findings }].")];
        }

        if ((UserPackEdits.CheckStoredJson("definition", definition) ?? UserPackEdits.CheckStoredJson("examples", examples)) is { } unstorable)
        {
            return [unstorable];
        }

        if ((PackLimits.CheckRuleExamples(examples) ?? PackLimits.CheckRule(CountOf(definition, "checks"), CountOf(examples, null))) is { } limit)
        {
            return [limit];
        }

        var origin = official?.OriginOf(key, type, definition) ?? RuleOrigin.User;
        var diagnostics = Diagnostics(new UserPackRule(key, type, title!.Trim(), definition, examples), origin, cancellationToken);
        return [.. diagnostics.Where(d => d.Code != RuleErrorCodes.ExampleFailed).Select(d => Invalid(FieldOf(d), MessageOf(d)))];
    }

    /// <summary>The request field a rule diagnostic is about: <c>examples…</c> as is, the definition's paths under
    /// <c>definition</c> (<c>definition.checks[0].that</c>; <c>$</c> is <c>definition</c>).</summary>
    public static string FieldOf(RuleDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        var path = diagnostic.Path;
        if (path.StartsWith("examples", StringComparison.Ordinal))
        {
            return path;
        }

        return path is "$" or "" ? "definition" : "definition." + path;
    }

    /// <summary>A diagnostic as a field message: <c>CODE (at 4): message</c>, or <c>CODE: message</c> with no position.</summary>
    public static string MessageOf(RuleDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        return diagnostic.Position is { } p
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{diagnostic.Code} (at {p}): {diagnostic.Message}")
            : $"{diagnostic.Code}: {diagnostic.Message}";
    }

    /// <summary>The rules <paramref name="definition"/> names (<c>rule:</c> entries, then FR-515/FR-516 <c>compute:</c> and
    /// <c>fetch:</c>), distinct, in stage order.</summary>
    public static IReadOnlyList<string> NamedBy(PipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return [.. definition.AllStages
            .SelectMany(s => RuleReferences.Of(s, string.Empty).Select(r => r.Rule).Concat(RuleHandlers.Of(s, string.Empty).Select(r => r.Rule)))
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The length of array <paramref name="property"/> of <paramref name="json"/> (the root itself when
    /// <c>null</c>), or 0.</summary>
    private static int CountOf(string? json, string? property)
    {
        if (json is null)
        {
            return 0;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var list = property is null ? root : root.ValueKind == JsonValueKind.Object && root.TryGetProperty(property, out var p) ? p : default;
            return list.ValueKind == JsonValueKind.Array ? list.GetArrayLength() : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static JsonValueKind Kind(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind;
        }
        catch (JsonException)
        {
            return JsonValueKind.Undefined;
        }
    }

    private static string CacheKey(UserPackRule rule, RuleOrigin origin)
    {
        var text = string.Join('\u0001', rule.Key, rule.Type.ToWire(), rule.Definition, rule.Examples ?? string.Empty)
            + (origin == RuleOrigin.Official ? "\u0001official" : string.Empty);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static DomainError Invalid(string field, string message) =>
        new(EngineErrorCodes.Validation, message) { Field = field };
}
