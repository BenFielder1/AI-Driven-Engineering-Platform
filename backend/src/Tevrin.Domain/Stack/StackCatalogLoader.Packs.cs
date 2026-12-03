using System.Globalization;
using System.Text.Json;
using Tevrin.Domain.Review;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Stack;

public static partial class StackCatalogLoader
{
    // ---------- packs ----------

    private static (StackPack? Pack, StackPackStatus Status) LoadPack(string folder, Dictionary<string, string> files)
    {
        var prefix = $"{PacksFolder}{folder}/";
        var packFiles = files.Where(f => f.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        var hash = ContentHash(packFiles);
        var reasons = new List<string>();
        StackPackStatus Status(RawPack? r) => new(folder, r?.Layer, r?.Name, r?.Version, r?.Source is { } s ? new PackSource(s.Plugin ?? string.Empty, s.Version ?? string.Empty, s.Snapshot ?? string.Empty) : null, hash, reasons);

        if (!files.TryGetValue(prefix + ManifestFile, out var manifestText))
        {
            reasons.Add($"{prefix}{ManifestFile} is missing.");
            return (null, Status(null));
        }

        RawPack? raw;
        try
        {
            raw = JsonSerializer.Deserialize<RawPack>(manifestText, Json);
        }
        catch (JsonException ex)
        {
            reasons.Add($"{ManifestFile} is not valid: {ex.Message}");
            return (null, Status(null));
        }

        if (raw is null)
        {
            reasons.Add($"{ManifestFile} is empty.");
            return (null, Status(null));
        }

        string Required(string? value, string field, int max = 2000)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                reasons.Add($"{field} is required.");
                return string.Empty;
            }

            if (value.Trim().Length > max)
            {
                reasons.Add($"{field} is longer than {max} characters.");
            }

            return value.Trim();
        }

        var id = Required(raw.Id, "id", 100);
        if (id.Length > 0 && id != folder)
        {
            reasons.Add($"id '{id}' must equal the folder name '{folder}'.");
        }

        var layer = Required(raw.Layer, "layer", 20);
        if (layer.Length > 0 && !StackLayers.PackLayers.Contains(layer, StringComparer.Ordinal))
        {
            reasons.Add($"layer '{layer}' is not one of {string.Join(", ", StackLayers.PackLayers)}.");
        }

        var name = Required(raw.Name, "name", 100);
        var description = Required(raw.Description, "description");

        PackSource source = new(string.Empty, string.Empty, string.Empty);
        if (raw.Source is null)
        {
            reasons.Add("source is required: {plugin, version, snapshot}.");
        }
        else
        {
            source = new PackSource(
                Required(raw.Source.Plugin, "source.plugin", 100),
                Required(raw.Source.Version, "source.version", 50),
                Required(raw.Source.Snapshot, "source.snapshot", 10));
            if (source.Version.Length > 0 && !SemVer().IsMatch(source.Version))
            {
                reasons.Add($"source.version '{source.Version}' must be a semantic version.");
            }

            if (source.Snapshot.Length > 0 && !DateOnly.TryParseExact(source.Snapshot, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                reasons.Add($"source.snapshot '{source.Snapshot}' must be a date (yyyy-MM-dd).");
            }
        }

        var version = Required(raw.Version, "version", 50);
        // FR-326 (§4.77): the build metadata is +tevrin.<n>; the pre-0.8.0 +aide.<n> is still read.
        if (version.Length > 0 && (!PackVersion().IsMatch(version) || (source.Version.Length > 0 && !HasPackBuildMetadata(version, source.Version))))
        {
            reasons.Add($"version '{version}' must be '<source.version>+tevrin.<n>' (or the pre-0.8.0 '<source.version>+aide.<n>').");
        }

        var chips = Strings(raw.Chips, "chips", reasons);
        var isComponent = layer is StackLayers.Frontend or StackLayers.Backend;

        if (raw.DefaultPath is not null && !PackVocabulary.DefaultPaths.Contains(raw.DefaultPath, StringComparer.Ordinal))
        {
            reasons.Add($"defaultPath '{raw.DefaultPath}' is not one of {string.Join(", ", PackVocabulary.DefaultPaths)} or null.");
        }

        if (raw.PublicEnvPrefix is not null)
        {
            if (layer != StackLayers.Frontend)
            {
                reasons.Add("publicEnvPrefix is for frontend packs only.");
            }
            else if (!PackVocabulary.PublicEnvPrefixes.Contains(raw.PublicEnvPrefix, StringComparer.Ordinal))
            {
                reasons.Add($"publicEnvPrefix '{raw.PublicEnvPrefix}' is not one of {string.Join(", ", PackVocabulary.PublicEnvPrefixes)} or null.");
            }
        }

        if (isComponent && raw.Runtime is null)
        {
            reasons.Add("runtime is required for frontend and backend packs.");
        }
        else if (raw.Runtime is not null && !isComponent)
        {
            reasons.Add("runtime is for frontend and backend packs only.");
        }
        else if (raw.Runtime is not null && !PackVocabulary.Runtimes.Contains(raw.Runtime, StringComparer.Ordinal))
        {
            reasons.Add($"runtime '{raw.Runtime}' is not one of {string.Join(", ", PackVocabulary.Runtimes)}.");
        }

        var modes = new List<PackMode>();
        foreach (var (m, i) in (raw.Modes ?? []).Select((m, i) => (m, i)))
        {
            var modeId = Required(m.Id, $"modes[{i}].id", 50);
            if (modeId.Length > 0 && !KebabId().IsMatch(modeId))
            {
                reasons.Add($"modes[{i}].id '{modeId}' must be lowercase kebab-case.");
            }

            if (modes.Any(x => x.Id == modeId))
            {
                reasons.Add($"modes[{i}].id '{modeId}' is listed twice.");
            }

            modes.Add(new PackMode(modeId, Required(m.Name, $"modes[{i}].name", 100), Required(m.Description, $"modes[{i}].description")));
        }

        var specSections = new List<PackSpecSection>();
        foreach (var (s, i) in (raw.SpecSections ?? []).Select((s, i) => (s, i)))
        {
            var title = Required(s.Title, $"specSections[{i}].title", 200);
            if (specSections.Any(x => string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase)))
            {
                reasons.Add($"specSections[{i}].title '{title}' is listed twice.");
            }

            specSections.Add(new PackSpecSection(title, Required(s.Guidance, $"specSections[{i}].guidance", 4000), When(s.When, $"specSections[{i}].when", reasons)));
        }

        // The skill and its sections.
        var skill = string.Empty;
        IReadOnlyList<string> sections = [];
        if (!files.TryGetValue(prefix + SkillFile, out var skillText) || string.IsNullOrWhiteSpace(skillText))
        {
            reasons.Add($"{prefix}{SkillFile} is missing or empty.");
        }
        else
        {
            skill = Text(skillText).Trim();
            sections = SkillSections.Parse(skill);
            if (!HasProvenance(skill, $"{source.Plugin}@{source.Version}"))
            {
                reasons.Add($"{SkillFile} must start with a provenance comment naming its source: <!-- Adapted from stack-packs {source.Plugin}@{source.Version} … -->.");
            }

            foreach (var duplicate in sections.GroupBy(s => s, StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                reasons.Add($"{SkillFile} has the section '{duplicate.Key}' twice.");
            }

            if (sections.Count == 0)
            {
                reasons.Add($"{SkillFile} has no '## ' sections.");
            }
        }

        var ownership = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (agent, globs) in raw.Ownership ?? [])
        {
            if (!StackAgents.All.Contains(agent, StringComparer.Ordinal))
            {
                reasons.Add($"ownership: '{agent}' isn't a specialist key ({string.Join(", ", StackAgents.All)}).");
                continue;
            }

            ownership[agent] = Globs(globs, $"ownership.{agent}", reasons, allowNegation: true);
        }

        var agentSections = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (agent, names) in raw.AgentSections ?? [])
        {
            if (!StackAgents.All.Contains(agent, StringComparer.Ordinal))
            {
                reasons.Add($"agentSections: '{agent}' isn't a specialist key ({string.Join(", ", StackAgents.All)}).");
                continue;
            }

            var list = Strings(names, $"agentSections.{agent}", reasons);
            foreach (var section in list.Where(s => s != PackVocabulary.WholeSkill))
            {
                if (SkillSections.Normalise(section) == PackVocabulary.AgentAutonomySection)
                {
                    reasons.Add($"agentSections.{agent} names the section '{section}', which no agent loads (§4.16).");
                }
                else if (!sections.Contains(SkillSections.Normalise(section), StringComparer.Ordinal))
                {
                    reasons.Add($"agentSections.{agent} names the section '{section}', which {SkillFile} doesn't have (it has: {string.Join(", ", sections)}).");
                }
            }

            if (list.Contains(PackVocabulary.WholeSkill, StringComparer.Ordinal) && list.Count > 1)
            {
                reasons.Add($"agentSections.{agent}: '*' already loads every section.");
            }

            agentSections[agent] = list;
        }

        var planRules = ReadPlanRules(raw.PlanRules, reasons);

        var protectedPaths = new List<PackProtectedPath>();
        foreach (var (p, i) in (raw.ProtectedPaths ?? []).Select((p, i) => (p, i)))
        {
            var glob = Glob(p.Glob, $"protectedPaths[{i}].glob", reasons, allowNegation: false);
            protectedPaths.Add(new PackProtectedPath(glob, p.ExistingOnBase ?? false, Globs(p.Except, $"protectedPaths[{i}].except", reasons, allowNegation: false), Required(p.Reason, $"protectedPaths[{i}].reason", 500)));
        }

        var generatedFiles = new List<PackGeneratedFile>();
        foreach (var (g, i) in (raw.GeneratedFiles ?? []).Select((g, i) => (g, i)))
        {
            var handling = Required(g.Handling, $"generatedFiles[{i}].handling", 20);
            if (handling.Length > 0 && !PackVocabulary.GeneratedFileHandling.Contains(handling, StringComparer.Ordinal))
            {
                reasons.Add($"generatedFiles[{i}].handling '{handling}' is not one of {string.Join(", ", PackVocabulary.GeneratedFileHandling)}.");
            }

            generatedFiles.Add(new PackGeneratedFile(Glob(g.Glob, $"generatedFiles[{i}].glob", reasons, allowNegation: false), handling, NullIfBlank(g.CiCheck)));
        }

        var env = new List<PackEnvVar>();
        foreach (var (e, i) in (raw.RequiredEnv ?? []).Select((e, i) => (e, i)))
        {
            var where = $"requiredEnv[{i}]";
            var key = Required(e.Key, $"{where}.key", 200);
            if (key.Length > 0 && !EnvKey().IsMatch(key))
            {
                reasons.Add($"{where}.key '{key}' must be UPPER_SNAKE_CASE.");
            }

            if (env.Any(x => x.Key == key))
            {
                reasons.Add($"{where}.key '{key}' is listed twice.");
            }

            var appliesTo = Strings(e.AppliesTo, $"{where}.appliesTo", reasons, required: true);
            foreach (var c in appliesTo.Where(c => !PackVocabulary.Components.Contains(c, StringComparer.Ordinal)))
            {
                reasons.Add($"{where}.appliesTo: '{c}' is not one of {string.Join(", ", PackVocabulary.Components)}.");
            }

            var targets = Strings(e.Targets, $"{where}.targets", reasons, required: true);
            foreach (var t in targets.Where(t => !PackVocabulary.EnvTargets.Contains(t, StringComparer.Ordinal)))
            {
                reasons.Add($"{where}.targets: '{t}' is not one of {string.Join(", ", PackVocabulary.EnvTargets)}.");
            }

            if (e.Sensitive is null || e.Public is null)
            {
                reasons.Add($"{where}: sensitive and public are required.");
            }
            else if (e.Sensitive == true && e.Public == true)
            {
                reasons.Add($"{where}: a variable can't be both sensitive and public.");
            }

            env.Add(new PackEnvVar(key, appliesTo, targets, e.Sensitive ?? false, e.Public ?? false, Required(e.Description, $"{where}.description"), When(e.When, $"{where}.when", reasons)));
        }

        var checklist = new List<PackChecklistItem>();
        foreach (var (c, i) in (raw.Review?.Checklist ?? []).Select((c, i) => (c, i)))
        {
            var where = $"review.checklist[{i}]";
            if (!EnumStrings.TryParse<ReviewCategory>(c.Category, out var category))
            {
                reasons.Add($"{where}.category '{c.Category}' is not one of {string.Join(", ", EnumStrings.Values<ReviewCategory>())}.");
            }

            if (!EnumStrings.TryParse<Severity>(c.Severity, out var severity))
            {
                reasons.Add($"{where}.severity '{c.Severity}' is not one of {string.Join(", ", EnumStrings.Values<Severity>())}.");
            }

            checklist.Add(new PackChecklistItem(Required(c.Item, $"{where}.item"), category, severity));
        }

        var deterministic = Strings(raw.Review?.Deterministic, "review.deterministic", reasons);
        foreach (var rule in deterministic.Where(r => !PackVocabulary.DeterministicRules.Contains(r, StringComparer.Ordinal)))
        {
            reasons.Add($"review.deterministic: '{rule}' is not one of {string.Join(", ", PackVocabulary.DeterministicRules)}.");
        }

        IReadOnlyList<string>? gate = null;
        if (raw.Gate is not null)
        {
            if (!isComponent)
            {
                reasons.Add("gate is for frontend and backend packs only.");
            }

            gate = Strings(raw.Gate, "gate", reasons);
        }

        PackMigrate? migrate = null;
        if (raw.Migrate is not null)
        {
            if (layer != StackLayers.Data)
            {
                reasons.Add("migrate is for data packs only.");
            }

            migrate = new PackMigrate(Required(raw.Migrate.Command, "migrate.command", 500), raw.Migrate.NeedsDirectUrl ?? false);
        }

        PackDeploy? deploy = null;
        if (raw.Deploy is null && layer == StackLayers.Deploy)
        {
            reasons.Add("deploy is required for deploy packs: {provider, shapes}.");
        }
        else if (raw.Deploy is not null)
        {
            if (layer != StackLayers.Deploy)
            {
                reasons.Add("deploy is for deploy packs only.");
            }

            var provider = Required(raw.Deploy.Provider, "deploy.provider", 50);
            if (provider.Length > 0 && !KebabId().IsMatch(provider))
            {
                reasons.Add($"deploy.provider '{provider}' must be lowercase kebab-case.");
            }

            var shapes = new List<PackDeployShape>();
            foreach (var (s, i) in (raw.Deploy.Shapes ?? []).Select((s, i) => (s, i)))
            {
                var shapeId = Required(s.Id, $"deploy.shapes[{i}].id", 50);
                if (shapes.Any(x => x.Id == shapeId))
                {
                    reasons.Add($"deploy.shapes[{i}].id '{shapeId}' is listed twice.");
                }

                var component = Required(s.Component, $"deploy.shapes[{i}].component", 20);
                if (component.Length > 0 && !PackVocabulary.Components.Contains(component, StringComparer.Ordinal))
                {
                    reasons.Add($"deploy.shapes[{i}].component '{component}' is not one of {string.Join(", ", PackVocabulary.Components)}.");
                }

                var runtimes = Strings(s.Runtimes, $"deploy.shapes[{i}].runtimes", reasons);
                foreach (var r in runtimes.Where(r => !PackVocabulary.Runtimes.Contains(r, StringComparer.Ordinal)))
                {
                    reasons.Add($"deploy.shapes[{i}].runtimes: '{r}' is not one of {string.Join(", ", PackVocabulary.Runtimes)}.");
                }

                shapes.Add(new PackDeployShape(shapeId, component, runtimes));
            }

            if (shapes.Count == 0)
            {
                reasons.Add("deploy.shapes: at least one shape is required.");
            }

            deploy = new PackDeploy(provider, shapes);
        }

        var requiredFiles = ReadRequiredFiles(raw.RequiredFiles, layer, reasons);

        if (reasons.Count > 0)
        {
            return (null, Status(raw));
        }

        var manifest = new PackManifest
        {
            Id = id,
            Layer = layer,
            Name = name,
            Version = version,
            Source = source,
            Chips = chips,
            Description = description,
            DefaultPath = raw.DefaultPath,
            PublicEnvPrefix = raw.PublicEnvPrefix,
            Runtime = raw.Runtime,
            Modes = modes,
            SpecSections = specSections,
            Ownership = ownership,
            AgentSections = agentSections,
            PlanRules = planRules,
            ProtectedPaths = protectedPaths,
            GeneratedFiles = generatedFiles,
            RequiredEnv = env,
            Review = new PackReview(checklist, deterministic),
            Gate = gate,
            Migrate = migrate,
            Deploy = deploy,
            RequiredFiles = requiredFiles,
        };
        return (new StackPack(manifest, skill, sections, hash), Status(raw));
    }

    /// <summary>The longest required-content line of a required file (FR-241).</summary>
    private const int MaxRequiredContentLength = 500;

    /// <summary>
    /// FR-241, §4.40: a deploy pack's required files. Each path and alternative is a plain relative path (no glob, no escape,
    /// declared once); the owner is a specialist key (an unknown agent is a load error); the folder is one of
    /// <see cref="PackVocabulary.RequiredFileFolders"/>; the content has at least one line.
    /// </summary>
    private static List<PackRequiredFile> ReadRequiredFiles(IReadOnlyList<RawRequiredFile>? raw, string layer, List<string> reasons)
    {
        var files = new List<PackRequiredFile>();
        if (raw is null)
        {
            return files;
        }

        if (raw.Count > 0 && layer != StackLayers.Deploy)
        {
            reasons.Add("requiredFiles is for deploy packs only.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (f, i) in raw.Select((f, i) => (f, i)))
        {
            var where = $"requiredFiles[{i}]";
            string FilePath(string? value, string field)
            {
                var path = NormalisePath(value?.Trim() ?? string.Empty);
                if (path.Length == 0)
                {
                    reasons.Add($"{field} is required.");
                }
                else if (path.Length > PathGlob.MaxLength || path.IndexOfAny(['*', '?', '{', '}', '!']) >= 0 || Execution.PathRules.IsUnsafe(path)
                    || Execution.PathRules.HasUnsafeCharacters(path) || path.EndsWith('/'))
                {
                    reasons.Add($"{field} '{value}' must be a plain relative file path (no glob, no '..').");
                }
                else if (!seen.Add(path))
                {
                    reasons.Add($"{field} '{path}' is listed twice.");
                }

                return path;
            }

            var path = FilePath(f.Path, $"{where}.path");
            var alternatives = (f.Alternatives ?? []).Select((a, j) => FilePath(a, $"{where}.alternatives[{j}]")).ToList();
            var owner = f.Owner?.Trim() ?? string.Empty;
            if (!StackAgents.All.Contains(owner, StringComparer.Ordinal))
            {
                reasons.Add($"{where}.owner '{f.Owner}' isn't a specialist key ({string.Join(", ", StackAgents.All)}).");
            }

            var folder = f.Folder?.Trim() ?? string.Empty;
            if (!PackVocabulary.RequiredFileFolders.Contains(folder, StringComparer.Ordinal))
            {
                reasons.Add($"{where}.folder '{f.Folder}' is not one of {string.Join(", ", PackVocabulary.RequiredFileFolders)}.");
            }

            var content = Strings(f.Content, $"{where}.content", reasons, required: true);
            foreach (var line in content.Where(l => l.Length > MaxRequiredContentLength))
            {
                reasons.Add($"{where}.content has a line longer than {MaxRequiredContentLength} characters.");
            }

            files.Add(new PackRequiredFile(path, alternatives, owner, folder, content));
        }

        return files;
    }

    private static PackPlanRules ReadPlanRules(RawPlanRules? raw, List<string> reasons)
    {
        if (raw is null)
        {
            return PackPlanRules.Empty;
        }

        var order = (raw.Order ?? []).Select((o, i) =>
        {
            var before = Globs(o.Before, $"planRules.order[{i}].before", reasons, allowNegation: false, required: true);
            var after = Globs(o.After, $"planRules.order[{i}].after", reasons, allowNegation: false, required: true);
            return new PackOrderRule(before, after, o.Soft ?? false, NullIfBlank(o.Reason));
        }).ToList();

        var exclusive = (raw.Exclusive ?? []).Select((e, i) =>
        {
            var agent = e.Agent?.Trim() ?? string.Empty;
            if (!StackAgents.All.Contains(agent, StringComparer.Ordinal))
            {
                reasons.Add($"planRules.exclusive[{i}].agent '{e.Agent}' isn't a specialist key ({string.Join(", ", StackAgents.All)}).");
            }

            return new PackExclusiveRule(agent, Globs(e.NotWithGlobs, $"planRules.exclusive[{i}].notWithGlobs", reasons, allowNegation: false, required: true), NullIfBlank(e.Reason));
        }).ToList();

        var limits = (raw.MaxFilesPerStep ?? []).Select((l, i) =>
        {
            var glob = Glob(l.Glob, $"planRules.maxFilesPerStep[{i}].glob", reasons, allowNegation: false);
            if (l.Max is not (>= 1 and <= 100))
            {
                reasons.Add($"planRules.maxFilesPerStep[{i}].max must be from 1 to 100.");
            }

            return new PackFileLimit(glob, l.Max ?? 1);
        }).ToList();

        return new PackPlanRules(order, exclusive, limits);
    }
}
