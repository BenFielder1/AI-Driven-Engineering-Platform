using System.Text.RegularExpressions;

namespace Tevrin.Domain.Stack;

public static partial class StackCatalogLoader
{
    // ---------- catalog.json ----------

    private static List<StackLayer> ReadLayers(IReadOnlyList<RawLayer>? raw, Action<string> error)
    {
        var layers = new List<StackLayer>();
        foreach (var (l, i) in (raw ?? []).Select((l, i) => (l, i)))
        {
            if (string.IsNullOrWhiteSpace(l.Id) || string.IsNullOrWhiteSpace(l.Name) || string.IsNullOrWhiteSpace(l.Description))
            {
                error($"layers[{i}] needs id, name and description.");
                continue;
            }

            layers.Add(new StackLayer(l.Id.Trim(), l.Name.Trim(), l.Description.Trim()));
        }

        if (!layers.Select(l => l.Id).SequenceEqual(StackLayers.CatalogLayers, StringComparer.Ordinal))
        {
            error($"layers must be, in order: {string.Join(", ", StackLayers.CatalogLayers)}.");
        }

        return layers;
    }

    private static List<StackChoice> ReadChoices(
        IReadOnlyList<RawChoice>? raw, Dictionary<string, StackPack> packs, List<string> packFolders, Action<string> error)
    {
        var choices = new List<StackChoice>();
        foreach (var (c, i) in (raw ?? []).Select((c, i) => (c, i)))
        {
            var id = c.Id?.Trim() ?? string.Empty;
            var where = $"choices[{i}] '{id}'";
            if (StackChoices.IndexOf(id) < 0)
            {
                error($"choices[{i}].id '{id}' is not one of {string.Join(", ", StackChoices.Order)}.");
                continue;
            }

            if (c.Layer != StackChoices.LayerOf(id))
            {
                error($"{where}: layer must be '{StackChoices.LayerOf(id)}'.");
            }

            if (string.IsNullOrWhiteSpace(c.Name))
            {
                error($"{where}: name is required.");
            }

            var options = new List<StackOption>();
            foreach (var (o, j) in (c.Options ?? []).Select((o, j) => (o, j)))
            {
                if (ReadOption(id, o, $"{where} options[{j}]", packs, packFolders, error) is { } option)
                {
                    if (options.Any(x => x.Id == option.Id))
                    {
                        error($"{where}: the option '{option.Id}' is listed twice.");
                    }

                    options.Add(option);
                }
            }

            var hasNone = options.Any(o => o.Id == StackIds.None);
            if (StackChoices.WithNone.Contains(id, StringComparer.Ordinal) && !hasNone)
            {
                error($"{where} must offer '{StackIds.None}'.");
            }
            else if (!StackChoices.WithNone.Contains(id, StringComparer.Ordinal) && hasNone)
            {
                error($"{where} can't offer '{StackIds.None}'.");
            }

            choices.Add(new StackChoice(id, StackChoices.LayerOf(id), c.Name?.Trim() ?? string.Empty, options));
        }

        if (!choices.Select(c => c.Id).SequenceEqual(StackChoices.Order, StringComparer.Ordinal))
        {
            error($"choices must be, in order: {string.Join(", ", StackChoices.Order)}.");
        }

        return choices;
    }

    private static StackOption? ReadOption(
        string choice, RawOption o, string where, Dictionary<string, StackPack> packs, List<string> packFolders, Action<string> error)
    {
        var id = o.Id?.Trim() ?? string.Empty;
        if (!KebabId().IsMatch(id))
        {
            error($"{where}: id '{o.Id}' must be lowercase kebab-case.");
            return null;
        }

        StackPack? pack = null;
        if (o.Pack is not null)
        {
            if (choice == StackChoices.OriginModel || id == StackIds.None)
            {
                error($"{where} '{id}' can't name a pack.");
            }
            else if (!packFolders.Contains(o.Pack, StringComparer.Ordinal))
            {
                error($"{where} '{id}' names the pack '{o.Pack}', which isn't in {PacksFolder} (missing {PacksFolder}{o.Pack}/{ManifestFile}).");
            }
            else if (packs.TryGetValue(o.Pack, out pack))
            {
                var allowedLayers = choice switch
                {
                    StackChoices.FrontendHost or StackChoices.BackendHost => new[] { StackLayers.Deploy },
                    StackChoices.DatabaseHost => new[] { StackLayers.Data, StackLayers.Deploy },
                    StackChoices.Local => new[] { StackLayers.Local },
                    _ => new[] { StackChoices.LayerOf(choice) },
                };
                if (!allowedLayers.Contains(pack.Manifest.Layer, StringComparer.Ordinal))
                {
                    error($"{where} '{id}': the pack '{o.Pack}' is a {pack.Manifest.Layer} pack, not {string.Join(" or ", allowedLayers)}.");
                }

                if (choice is StackChoices.Frontend or StackChoices.Backend or StackChoices.Data or StackChoices.Vcs or StackChoices.FrontendHost or StackChoices.BackendHost
                    && id != o.Pack)
                {
                    error($"{where}: the option id '{id}' must equal its pack id '{o.Pack}'.");
                }
            }
        }
        else if (choice is StackChoices.Frontend or StackChoices.Backend or StackChoices.Data or StackChoices.Vcs or StackChoices.FrontendHost or StackChoices.BackendHost
            && id != StackIds.None)
        {
            error($"{where} '{id}' must name its pack.");
        }

        var name = NullIfBlank(o.Name) ?? pack?.Manifest.Name;
        var description = NullIfBlank(o.Description) ?? pack?.Manifest.Description;
        if (name is null || description is null)
        {
            if (o.Pack is null)
            {
                error($"{where} '{id}' needs a name and a description (or a pack).");
            }

            name ??= id;
            description ??= string.Empty;
        }

        if (o.Mode is not null)
        {
            if (choice != StackChoices.Data || pack is null || !pack.Manifest.Modes.Any(m => m.Id == o.Mode))
            {
                error($"{where} '{id}': mode '{o.Mode}' must be a mode of its data pack.");
            }
        }

        if (choice == StackChoices.Vcs)
        {
            if (string.IsNullOrWhiteSpace(o.VcsHost) || !KebabId().IsMatch(o.VcsHost))
            {
                error($"{where} '{id}' needs a vcsHost (kebab-case).");
            }

            if (o.SelfManagedVcsHost is not null && !KebabId().IsMatch(o.SelfManagedVcsHost))
            {
                error($"{where} '{id}': selfManagedVcsHost must be kebab-case.");
            }
        }
        else if (o.VcsHost is not null || o.SelfManagedVcsHost is not null)
        {
            error($"{where} '{id}': vcsHost and selfManagedVcsHost are for VCS options only.");
        }

        return new StackOption
        {
            Id = id,
            Name = name.Trim(),
            Description = description.Trim(),
            Chips = o.Chips is { } chips ? [.. chips.OfType<string>().Where(x => x.Trim().Length > 0).Select(x => x.Trim())] : pack?.Manifest.Chips ?? [],
            Pack = o.Pack,
            Mode = o.Mode,
            VcsHost = NullIfBlank(o.VcsHost),
            SelfManagedVcsHost = NullIfBlank(o.SelfManagedVcsHost),
        };
    }

    private static StackRules ReadRules(RawRules? raw, List<StackChoice> choices, Action<string> error)
    {
        var statements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rule, text) in raw?.Statements ?? [])
        {
            if (!RuleId().IsMatch(rule) || string.IsNullOrWhiteSpace(text))
            {
                error($"rules.statements: '{rule}' needs an id like R1 and a statement.");
                continue;
            }

            statements[rule] = text.Trim();
        }

        StackChoice? Choice(string id) => choices.FirstOrDefault(c => c.Id == id);
        var vcsHosts = (Choice(StackChoices.Vcs)?.Options ?? [])
            .SelectMany(o => new[] { o.VcsHost, o.SelfManagedVcsHost })
            .OfType<string>()
            .ToList();

        IReadOnlyList<string> FactValues(string fact) => fact switch
        {
            StackFacts.VcsHost => vcsHosts,
            StackFacts.NextjsMode => StackFacts.NextjsModes,
            StackFacts.SeparateFrontend or StackFacts.SeparateBackend or StackFacts.SeparateDatabase => StackFacts.YesNo,
            _ => [.. (Choice(fact)?.Options ?? []).Select(o => o.Id)],
        };

        List<StackClause> Clauses(IReadOnlyList<Dictionary<string, List<string>>>? rawClauses, int position, string where)
        {
            var clauses = new List<StackClause>();
            foreach (var (clause, k) in (rawClauses ?? []).Select((c, k) => (c, k)))
            {
                if (clause.Count == 0)
                {
                    error($"{where}[{k}] is empty.");
                    continue;
                }

                var facts = new Dictionary<string, StackFactMatch>(StringComparer.Ordinal);
                foreach (var (fact, values) in clause)
                {
                    if (!StackFacts.IsKnown(fact))
                    {
                        error($"{where}[{k}]: '{fact}' isn't a known fact.");
                        continue;
                    }

                    if (StackFacts.PositionOf(fact) >= position)
                    {
                        error($"{where}[{k}]: '{fact}' isn't chosen before this rule's choice (rules may only depend on earlier choices).");
                    }

                    var positive = values.Where(v => !v.StartsWith('!')).ToList();
                    var negative = values.Where(v => v.StartsWith('!')).Select(v => v[1..]).ToList();
                    var known = FactValues(fact);
                    foreach (var unknown in positive.Concat(negative).Where(v => !known.Contains(v, StringComparer.Ordinal)))
                    {
                        error($"{where}[{k}].{fact}: '{unknown}' is not one of {string.Join(", ", known)}.");
                    }

                    if (values.Count == 0)
                    {
                        error($"{where}[{k}].{fact} lists no values.");
                    }

                    facts[fact] = new StackFactMatch(positive, negative);
                }

                clauses.Add(new StackClause(facts));
            }

            return clauses;
        }

        var constraints = new List<StackConstraint>();
        foreach (var (c, i) in (raw?.Constraints ?? []).Select((c, i) => (c, i)))
        {
            var where = $"rules.constraints[{i}]";
            var rule = c.Rule?.Trim() ?? string.Empty;
            if (!statements.ContainsKey(rule))
            {
                error($"{where}: rule '{c.Rule}' has no statement in rules.statements.");
            }

            var targetChoices = c.Choices ?? [];
            if (targetChoices.Count == 0)
            {
                error($"{where}: choices lists no choice.");
            }

            var position = int.MaxValue;
            foreach (var choiceId in targetChoices)
            {
                var choice = Choice(choiceId);
                if (choice is null || choiceId == StackChoices.OriginModel)
                {
                    error($"{where}: '{choiceId}' isn't a choice rules can constrain.");
                    continue;
                }

                position = Math.Min(position, StackChoices.IndexOf(choiceId));
                foreach (var option in (c.Options ?? []).Where(o => choice.Find(o) is null))
                {
                    error($"{where}: '{option}' is not an option of {choiceId}.");
                }
            }

            if (c.Options is not { Count: > 0 })
            {
                error($"{where}: options lists no option.");
            }

            var state = c.State switch
            {
                "forbidden" => StackOptionState.Forbidden,
                "caveat" => StackOptionState.Caveat,
                _ => (StackOptionState?)null,
            };
            if (state is null)
            {
                error($"{where}: state '{c.State}' must be forbidden or caveat.");
            }

            var text = c.Text?.Trim() ?? string.Empty;
            if (text.Length == 0)
            {
                error($"{where}: text is required.");
            }

            foreach (Match placeholder in Placeholder().Matches(text))
            {
                var name = placeholder.Groups[1].Value;
                if (name != "option" && (StackChoices.IndexOf(name) < 0 || StackChoices.IndexOf(name) >= position))
                {
                    error($"{where}: the placeholder '{{{name}}}' must be {{option}} or an earlier choice.");
                }
            }

            constraints.Add(new StackConstraint(
                rule,
                targetChoices,
                c.Options ?? [],
                state ?? StackOptionState.Forbidden,
                Clauses(c.When, position, $"{where}.when"),
                Clauses(c.Unless, position, $"{where}.unless"),
                text));
        }

        var origin = Choice(StackChoices.OriginModel);
        var originPosition = StackChoices.IndexOf(StackChoices.OriginModel);
        var originRules = new List<OriginModelRule>();
        foreach (var (o, i) in (raw?.OriginModel ?? []).Select((o, i) => (o, i)))
        {
            var where = $"rules.originModel[{i}]";
            var allowed = o.Allowed ?? [];
            foreach (var model in allowed.Where(m => origin?.Find(m) is null))
            {
                error($"{where}: '{model}' is not an origin model option.");
            }

            if (allowed.Count > 0 && (o.Default is null || !allowed.Contains(o.Default, StringComparer.Ordinal)))
            {
                error($"{where}: default must be one of the allowed models.");
            }
            else if (allowed.Count == 0 && o.Default is not null)
            {
                error($"{where}: a default needs allowed models.");
            }

            if (string.IsNullOrWhiteSpace(o.Text))
            {
                error($"{where}: text is required.");
            }

            originRules.Add(new OriginModelRule(Clauses(o.When, originPosition, $"{where}.when"), allowed, o.Default, o.Text?.Trim() ?? string.Empty));
        }

        if (originRules.Count == 0 || originRules[^1].When.Count > 0)
        {
            error("rules.originModel must end with an entry without 'when' (the table must cover every composition).");
        }

        if (!statements.ContainsKey("R10"))
        {
            error("rules.statements must state R10 (the origin model rule).");
        }

        var defaults = new List<StackDefault>();
        foreach (var (d, i) in (raw?.Defaults ?? []).Select((d, i) => (d, i)))
        {
            var where = $"rules.defaults[{i}]";
            var choice = d.Choice is null ? null : Choice(d.Choice);
            if (choice is null || choice.Id == StackChoices.OriginModel)
            {
                error($"{where}: '{d.Choice}' isn't a choice with defaults (the origin model's come from rules.originModel).");
                continue;
            }

            var position = StackChoices.IndexOf(choice.Id);
            if ((d.Option is null) == (d.SameAs is null))
            {
                error($"{where} needs exactly one of option and sameAs.");
            }

            if (d.Option is not null && choice.Find(d.Option) is null)
            {
                error($"{where}: '{d.Option}' is not an option of {choice.Id}.");
            }

            if (d.SameAs is not null && (StackChoices.IndexOf(d.SameAs) < 0 || StackChoices.IndexOf(d.SameAs) >= position))
            {
                error($"{where}: sameAs '{d.SameAs}' must be an earlier choice.");
            }

            if (d.Implicit == true && d.SameAs is not null)
            {
                error($"{where}: a sameAs default can't be implicit.");
            }

            defaults.Add(new StackDefault(choice.Id, d.Option, d.SameAs, Clauses(d.When, position, $"{where}.when"), d.Implicit ?? false));
        }

        return new StackRules { Statements = statements, Constraints = constraints, OriginModel = originRules, Defaults = defaults };
    }

    private static List<StackRecommendation> ReadRecommendations(IReadOnlyList<RawRecommendation>? raw, List<StackChoice> choices, Action<string> error)
    {
        var list = new List<StackRecommendation>();
        foreach (var (r, i) in (raw ?? []).Select((r, i) => (r, i)))
        {
            var where = $"recommendations[{i}]";
            var id = r.Id?.Trim() ?? string.Empty;
            if (!KebabId().IsMatch(id) || list.Any(x => x.Id == id))
            {
                error($"{where}: id '{r.Id}' must be unique lowercase kebab-case.");
            }

            if (string.IsNullOrWhiteSpace(r.Name))
            {
                error($"{where}: name is required.");
            }

            var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var (choiceId, options) in r.Choices ?? [])
            {
                var choice = choices.FirstOrDefault(c => c.Id == choiceId);
                if (choice is null)
                {
                    error($"{where}: '{choiceId}' isn't a choice.");
                    continue;
                }

                foreach (var option in options.Where(o => choice.Find(o) is null))
                {
                    error($"{where}: '{option}' is not an option of {choiceId}.");
                }

                map[choiceId] = options;
            }

            if (map.Count == 0)
            {
                error($"{where}: choices is empty.");
            }

            list.Add(new StackRecommendation(id, r.Name?.Trim() ?? string.Empty, map));
        }

        return list;
    }
}
