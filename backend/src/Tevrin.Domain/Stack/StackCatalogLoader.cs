using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Tevrin.Domain.Stack;

/// <summary>A catalog load problem (FR-122), attributed to a pack when it is about one.</summary>
public sealed record StackLoadError(string? Pack, string Message)
{
    public override string ToString() => Pack is null ? Message : $"{Pack}: {Message}";
}

/// <summary>The load status of one pack folder (Admin → Stack catalog): what could be read, its hash and its problems.</summary>
public sealed record StackPackStatus(
    string Id,
    string? Layer,
    string? Name,
    string? Version,
    PackSource? Source,
    string ContentHash,
    IReadOnlyList<string> Errors)
{
    public bool Loaded => Errors.Count == 0;
}

/// <summary>
/// The outcome of loading the catalog folder: the catalog (only when there were no errors at all), the version and hash
/// (whatever could be read), every error and the status of each pack folder.
/// </summary>
public sealed record StackCatalogLoadResult(
    StackCatalog? Catalog,
    string? Version,
    string ContentHash,
    IReadOnlyList<StackLoadError> Errors,
    IReadOnlyList<StackPackStatus> Packs);

/// <summary>
/// FR-113, FR-122, §4.16, §4.17: builds the <see cref="StackCatalog"/> from the files of <c>Agents/Stack/</c> (relative,
/// <c>/</c>-separated path → text). Pure: the files come from embedded resources in production and from fixtures in tests.
/// Every problem is collected and any problem fails the catalog: unknown JSON properties, missing files (packs, skills,
/// core files), unknown pack or option ids in options, rules and recommendations, rules that depend on later choices,
/// invalid globs, invalid vocabulary values, a missing provenance line, and <c>agentSections</c> naming a heading the
/// pack's <c>skill.md</c> doesn't have. The format is documented in <c>Stack/README.md</c>.
/// </summary>
public static partial class StackCatalogLoader
{
    public const string CatalogFile = "catalog.json";
    public const string PacksFolder = "packs/";
    public const string ManifestFile = "pack.json";
    public const string SkillFile = "skill.md";
    public const string StackApiContractFile = "core/stack-api-contract.md";
    public const string CompositionSummaryFile = "core/composition-summary.md";
    public const string AgentsFolder = "agents/";
    public const string LegacyFile = "legacy/presets.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Loads the catalog from <paramref name="files"/> (paths relative to the <c>Stack/</c> folder).</summary>
    public static StackCatalogLoadResult Load(IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var normalised = files.ToDictionary(f => NormalisePath(f.Key), f => f.Value, StringComparer.Ordinal);
        var hash = ContentHash(normalised);
        var errors = new List<StackLoadError>();
        void Error(string message) => errors.Add(new StackLoadError(null, message));

        // Packs: every folder under packs/, referenced or not.
        var packFolders = normalised.Keys
            .Where(k => k.StartsWith(PacksFolder, StringComparison.Ordinal))
            .Select(k => k[PacksFolder.Length..])
            .Where(rest => rest.Contains('/', StringComparison.Ordinal))
            .Select(rest => rest[..rest.IndexOf('/', StringComparison.Ordinal)])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var packs = new Dictionary<string, StackPack>(StringComparer.Ordinal);
        var statuses = new List<StackPackStatus>();
        foreach (var folder in packFolders)
        {
            var (pack, status) = LoadPack(folder, normalised);
            statuses.Add(status);
            errors.AddRange(status.Errors.Select(e => new StackLoadError(folder, e)));
            if (pack is not null)
            {
                packs[folder] = pack;
            }
        }

        // Core files and agent prompts.
        var apiContract = RequiredText(normalised, StackApiContractFile, Error);
        var summary = RequiredText(normalised, CompositionSummaryFile, Error);
        var agentPrompts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, text) in normalised.Where(f => f.Key.StartsWith(AgentsFolder, StringComparison.Ordinal)))
        {
            var name = path[AgentsFolder.Length..];
            if (name.Equals("README.md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var key = name.EndsWith(".md", StringComparison.Ordinal) ? name[..^3] : name;
            if (!StackAgents.All.Contains(key, StringComparer.Ordinal))
            {
                Error($"{path}: '{key}' isn't a specialist key ({string.Join(", ", StackAgents.All)}).");
                continue;
            }

            if (!HasProvenance(text))
            {
                Error($"{path} must start with a provenance comment (<!-- Adapted from … -->).");
            }

            agentPrompts[key] = Text(text);
        }

        // §4.23: the frozen 0.2.0 preset data (optional; validated when present).
        var legacy = ReadLegacy(normalised, Error);

        // catalog.json.
        if (!normalised.TryGetValue(CatalogFile, out var catalogText))
        {
            Error($"{CatalogFile} is missing.");
            return new StackCatalogLoadResult(null, null, hash, errors, statuses);
        }

        RawCatalog? raw;
        try
        {
            raw = JsonSerializer.Deserialize<RawCatalog>(catalogText, Json);
        }
        catch (JsonException ex)
        {
            Error($"{CatalogFile} is not valid: {ex.Message}");
            return new StackCatalogLoadResult(null, null, hash, errors, statuses);
        }

        if (raw is null)
        {
            Error($"{CatalogFile} is empty.");
            return new StackCatalogLoadResult(null, null, hash, errors, statuses);
        }

        var version = raw.Version?.Trim();
        if (version is null || !SemVer().IsMatch(version))
        {
            Error($"version '{raw.Version}' must be a semantic version (MAJOR.MINOR.PATCH).");
        }

        var layers = ReadLayers(raw.Layers, Error);
        var choices = ReadChoices(raw.Choices, packs, packFolders, Error);
        var rules = ReadRules(raw.Rules, choices, Error);
        var recommendations = ReadRecommendations(raw.Recommendations, choices, Error);

        if (errors.Count > 0)
        {
            return new StackCatalogLoadResult(null, version, hash, errors, statuses);
        }

        var catalog = new StackCatalog
        {
            Version = version!,
            ContentHash = hash,
            Layers = layers,
            Choices = choices,
            Packs = packs,
            Rules = rules,
            Recommendations = recommendations,
            StackApiContract = apiContract!,
            CompositionSummaryTemplate = summary!,
            AgentPrompts = agentPrompts,
            Legacy = legacy,
        };
        return new StackCatalogLoadResult(catalog, version, hash, errors, statuses);
    }

    /// <summary>
    /// §4.16 (the 0.2.0 preset hash algorithm, D-V2-12): SHA-256 (lowercase hex) over the files sorted by path (ordinal), each contributing
    /// <c>path \0 content \0</c> as UTF-8 with <c>\n</c> line endings and any BOM stripped.
    /// </summary>
    public static string ContentHash(IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var builder = new StringBuilder();
        foreach (var (path, text) in files.Select(f => (NormalisePath(f.Key), f.Value)).OrderBy(f => f.Item1, StringComparer.Ordinal))
        {
            builder.Append(path).Append('\0').Append(Text(text)).Append('\0');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    // ---------- legacy (§4.23) ----------

    /// <summary>
    /// <c>legacy/presets.json</c>: <c>{agentKeys: [{from, to, byFiles?: [{glob, to}]}], presets: [{id, name, version, owns: {v2Key: [globs]}}]}</c>.
    /// Every <c>to</c> is a 0.4.0 specialist key; every 0.2.0 key a preset's <c>owns</c> names has an <c>agentKeys</c> row.
    /// </summary>
    private static LegacyPresets ReadLegacy(Dictionary<string, string> files, Action<string> error)
    {
        if (!files.TryGetValue(LegacyFile, out var text))
        {
            return LegacyPresets.Empty;
        }

        RawLegacy? raw;
        try
        {
            raw = JsonSerializer.Deserialize<RawLegacy>(text, Json);
        }
        catch (JsonException ex)
        {
            error($"{LegacyFile} is not valid: {ex.Message}");
            return LegacyPresets.Empty;
        }

        var reasons = new List<string>();
        string? Specialist(string? key, string field)
        {
            if (key is null || !StackAgents.All.Contains(key.Trim(), StringComparer.Ordinal))
            {
                reasons.Add($"{field}: '{key}' isn't a specialist key ({string.Join(", ", StackAgents.All)}).");
                return null;
            }

            return key.Trim();
        }

        var rules = new List<LegacyAgentKeyRule>();
        foreach (var (row, i) in (raw?.AgentKeys ?? []).Select((r, i) => (r, i)))
        {
            var field = $"{LegacyFile} agentKeys[{i}]";
            var from = row.From?.Trim();
            if (from is null || !KebabId().IsMatch(from))
            {
                reasons.Add($"{field}.from: '{row.From}' must be a lowercase kebab-case 0.2.0 agent key.");
                continue;
            }

            if (rules.Any(r => r.From == from))
            {
                reasons.Add($"{field}.from: '{from}' is listed twice.");
            }

            var to = Specialist(row.To, $"{field}.to");
            var byFiles = new List<LegacyAgentByFiles>();
            foreach (var (by, j) in (row.ByFiles ?? []).Select((b, j) => (b, j)))
            {
                var glob = PathGlob.TryCreate(by.Glob?.Trim(), out var reason);
                if (glob is null)
                {
                    reasons.Add($"{field}.byFiles[{j}].glob: {reason}");
                }

                var byTo = Specialist(by.To, $"{field}.byFiles[{j}].to");
                if (glob is not null && byTo is not null)
                {
                    byFiles.Add(new LegacyAgentByFiles(glob, byTo));
                }
            }

            if (to is not null)
            {
                rules.Add(new LegacyAgentKeyRule(from, to, byFiles));
            }
        }

        var presets = new Dictionary<string, LegacyPreset>(StringComparer.Ordinal);
        foreach (var (preset, i) in (raw?.Presets ?? []).Select((p, i) => (p, i)))
        {
            var field = $"{LegacyFile} presets[{i}]";
            var id = preset.Id?.Trim();
            if (id is null || !KebabId().IsMatch(id) || presets.ContainsKey(id))
            {
                reasons.Add($"{field}.id: '{preset.Id}' must be a unique lowercase kebab-case preset id.");
                continue;
            }

            var version = preset.Version?.Trim();
            if (version is null || !SemVer().IsMatch(version))
            {
                reasons.Add($"{field}.version: '{preset.Version}' must be a semantic version.");
            }

            var owns = new Dictionary<string, GlobSet>(StringComparer.Ordinal);
            foreach (var (key, globs) in preset.Owns ?? new Dictionary<string, IReadOnlyList<string>?>())
            {
                if (rules.All(r => r.From != key))
                {
                    reasons.Add($"{field}.owns: '{key}' has no agentKeys row.");
                }

                owns[key] = GlobSet.Compile(globs, $"{field}.owns.{key}", reasons);
            }

            if (string.IsNullOrWhiteSpace(preset.Name))
            {
                reasons.Add($"{field}.name is required.");
            }

            presets[id] = new LegacyPreset(id, preset.Name?.Trim() ?? id, version ?? string.Empty, owns);
        }

        foreach (var reason in reasons)
        {
            error(reason);
        }

        return reasons.Count == 0 ? new LegacyPresets(rules, presets) : LegacyPresets.Empty;
    }

    // ---------- helpers ----------

    private static string? RequiredText(Dictionary<string, string> files, string path, Action<string> error)
    {
        if (!files.TryGetValue(path, out var text) || string.IsNullOrWhiteSpace(text))
        {
            error($"{path} is missing or empty.");
            return null;
        }

        if (!HasProvenance(text))
        {
            error($"{path} must start with a provenance comment (<!-- … -->).");
        }

        return Text(text).Trim();
    }

    private static bool HasProvenance(string text, string? source = null)
    {
        var first = Text(text).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;
        return first.StartsWith("<!--", StringComparison.Ordinal) && first.EndsWith("-->", StringComparison.Ordinal)
            && (source is null || first.StartsWith($"<!-- Adapted from stack-packs {source} ", StringComparison.Ordinal));
    }

    private static string? When(string? condition, string field, List<string> reasons)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return null;
        }

        if (!StackWhen.IsValid(condition, out var reason))
        {
            reasons.Add($"{field}: {reason}");
        }

        return condition.Trim();
    }

    private static string Glob(string? glob, string field, List<string> reasons, bool allowNegation)
    {
        var pattern = glob?.Trim() ?? string.Empty;
        var body = allowNegation && pattern.StartsWith('!') ? pattern[1..] : pattern;
        var expanded = body.Replace("{fe}", "frontend", StringComparison.Ordinal)
            .Replace("{be}", "backend", StringComparison.Ordinal)
            .Replace("{app}", "backend", StringComparison.Ordinal);
        if (Placeholder().Match(expanded) is { Success: true } unknown)
        {
            reasons.Add($"{field}: '{pattern}' has the unknown placeholder '{unknown.Value}' ({string.Join(", ", PackVocabulary.GlobPlaceholders)}).");
        }
        else if (PathGlob.TryCreate(expanded, out var reason) is null)
        {
            reasons.Add($"{field}: invalid glob '{pattern}': {reason}");
        }

        return pattern;
    }

    private static List<string> Globs(IReadOnlyList<string?>? globs, string field, List<string> reasons, bool allowNegation, bool required = false)
    {
        var list = (globs ?? []).Select(g => Glob(g, field, reasons, allowNegation)).ToList();
        if (required && list.Count == 0)
        {
            reasons.Add($"{field}: at least one glob is required.");
        }

        return list;
    }

    private static List<string> Strings(IReadOnlyList<string?>? values, string field, List<string> reasons, bool required = false)
    {
        var result = new List<string>();
        foreach (var value in values ?? [])
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                reasons.Add($"{field} has an empty entry.");
                continue;
            }

            result.Add(value.Trim());
        }

        if (required && result.Count == 0)
        {
            reasons.Add($"{field}: at least one entry is required.");
        }

        return result;
    }

    private static string Text(string text) => Tevrin.Engine.Domain.Artifacts.ContentHash.NormaliseLineEndings(text).TrimStart('﻿');

    private static string NormalisePath(string path) => path.Replace('\\', '/').TrimStart('/');

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SemVer();

    /// <summary>FR-326: the build-metadata tags a pack version may carry: <c>tevrin</c>, or <c>aide</c> before 0.8.0.</summary>
    public static readonly IReadOnlyList<string> PackVersionTags = ["tevrin", "aide"];

    /// <summary>FR-326: whether <paramref name="version"/> is <paramref name="sourceVersion"/> plus <c>+tevrin.</c> or <c>+aide.</c>.</summary>
    public static bool HasPackBuildMetadata(string version, string sourceVersion) =>
        PackVersionTags.Any(tag => version.StartsWith($"{sourceVersion}+{tag}.", StringComparison.Ordinal));

    /// <summary>FR-326: a pack version, <c>&lt;semver&gt;+tevrin.&lt;n&gt;</c> or the pre-0.8.0 <c>&lt;semver&gt;+aide.&lt;n&gt;</c>.</summary>
    public static bool IsPackVersion(string version) => PackVersion().IsMatch(version);

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?\+(?:tevrin|aide)\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex PackVersion();

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex KebabId();

    [GeneratedRegex("^[A-Z][A-Z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex EnvKey();

    [GeneratedRegex("^R[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex RuleId();

    [GeneratedRegex(@"\{([A-Za-z]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
