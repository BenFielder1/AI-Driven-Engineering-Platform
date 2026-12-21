using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-513 (1.0.0, §4.120): <c>{ rule: &lt;key&gt; }</c> references. A rule may be named in <c>requires</c>,
/// <c>validate</c> (a stage's or a binding's), <c>veto</c>, <c>conversation.stop</c> and
/// <c>aggregate.disagreement</c>, never in <c>loop.requires</c>. It must be a rule of the pack
/// (<see cref="PackCatalog.UnknownRuleCode"/>) that parses and is a <c>check</c> rule; each input it declares must be one
/// the place can supply: an artifact the definition declares, a <c>from_runs</c> list checked as a stage's is, and the
/// <see cref="DeclaredInputRules.Problem"/> rules (<c>output</c> not on a <c>requires</c>, <c>aggregate</c> only on an
/// aggregating stage). Each failure but the first is <c>DEF_RULE_INPUT</c> at the reference.
/// </summary>
public static partial class PipelineDefinitionValidator
{
    private sealed partial class Run
    {
        private void ValidateRuleReferences()
        {
            ValidateRuleHandlers(); // FR-515, FR-516: compute: and fetch: where a handler is named.
            foreach (var (stage, path) in _allStages)
            {
                foreach (var (rule, place, at) in RuleReferences.Of(stage, path))
                {
                    CheckRuleReference(stage, rule, place, at);
                }

                for (var j = 0; j < stage.Validate.Count; j++)
                {
                    RejectRuleWithAgent(stage.Validate[j], $"{path}.validate[{j}]");
                }

                for (var b = 0; b < stage.Agents.Count; b++)
                {
                    for (var j = 0; j < stage.Agents[b].Validate.Count; j++)
                    {
                        RejectRuleWithAgent(stage.Agents[b].Validate[j], $"{path}.agents[{b}].validate[{j}]");
                    }
                }

                var loopRequires = stage.Loop?.Requires ?? [];
                for (var j = 0; j < loopRequires.Count; j++)
                {
                    if (loopRequires[j] is RuleRequirement)
                    {
                        Add(DefinitionErrorCodes.RuleInput, $"{path}.loop.requires[{j}].rule",
                            "A 'loop.requires' can't name a rule; name it in the stage's 'requires'.");
                    }
                }
            }
        }

        private void RejectRuleWithAgent(StageValidation validation, string path)
        {
            if (validation.Rule is not null && validation.Agent is not null)
            {
                Add(DefinitionErrorCodes.Parse, path, "A 'validate' entry needs exactly one of 'guard', 'agent' and 'rule'.");
            }
        }

        private void CheckRuleReference(StageDefinition stage, string key, InputPlace place, string path)
        {
            if (string.IsNullOrEmpty(key))
            {
                Add(DefinitionErrorCodes.Parse, path, "A rule key is required.");
                return;
            }

            if (catalog.InvalidRules.TryGetValue(key, out var reason))
            {
                Add(DefinitionErrorCodes.RuleInput, path, $"Rule '{key}' has errors: {reason}");
                return;
            }

            if (!catalog.Rules.TryGetValue(key, out var rule))
            {
                Add(catalog.UnknownRuleCode, path, $"The pack has no rule '{key}'.");
                return;
            }

            if (rule.Type != UserPackRuleType.Check)
            {
                Add(DefinitionErrorCodes.RuleInput, path,
                    $"Rule '{key}' is a '{Common.EnumStrings.ToWire(rule.Type)}' rule; only a 'check' rule can be named here.");
                return;
            }

            CheckRuleInputs(stage, key, rule, place, path);
        }

        /// <summary>Each input rule <paramref name="key"/> declares is one <paramref name="place"/> can supply
        /// (<c>DEF_RULE_INPUT</c> at <c>&lt;path&gt;.inputs.&lt;name&gt;</c>).</summary>
        private void CheckRuleInputs(StageDefinition stage, string key, Rules.RuleDefinition rule, InputPlace place, string path)
        {
            foreach (var input in rule.Inputs?.Entries ?? [])
            {
                var at = $"{path}.inputs.{input.Name}";
                switch (input.Kind)
                {
                    case DeclaredInputKind.Artifact or DeclaredInputKind.ValidatorWarnings or DeclaredInputKind.ParseError
                        when !_artifactKeys.Contains(input.Artifact ?? string.Empty):
                        Add(DefinitionErrorCodes.RuleInput, at,
                            $"Rule '{key}' input '{input.Name}' reads artifact '{input.Artifact}', which this definition doesn't declare.");
                        continue;
                    case DeclaredInputKind.FromRuns when input.FromRuns is { } runs:
                        CheckFromRuns(runs, at + "." + DeclaredInputRules.FromRunsKey);
                        break;
                    case DeclaredInputKind.Fetch:
                        CheckFetchInput(key, rule, input, at);
                        break;
                }

                if (DeclaredInputRules.Problem(place, input, stage, definition) is { } problem)
                {
                    Add(DefinitionErrorCodes.RuleInput, at, $"Rule '{key}': {problem}");
                }
            }
        }

        /// <summary>
        /// FR-620 (1.1.0): a computation's <c>{ fetch: &lt;key&gt; }</c> input names one of the pack's data sources that
        /// parses, and every input that data source declares is one the computation declares too, the same way (the source
        /// runs with the computation's inputs). It runs in the computation's stage.
        /// </summary>
        private void CheckFetchInput(string key, Rules.RuleDefinition rule, DeclaredInput input, string at)
        {
            var source = input.Rule ?? string.Empty;
            if (catalog.InvalidRules.TryGetValue(source, out var reason))
            {
                Add(DefinitionErrorCodes.RuleInput, at, $"Rule '{key}' input '{input.Name}': data source '{source}' has errors: {reason}");
                return;
            }

            if (!catalog.Rules.TryGetValue(source, out var fetch))
            {
                Add(catalog.UnknownRuleCode, at, $"Rule '{key}' input '{input.Name}': the pack has no rule '{source}'.");
                return;
            }

            if (fetch is not Rules.FetchRule data)
            {
                Add(DefinitionErrorCodes.RuleInput, at,
                    $"Rule '{key}' input '{input.Name}': '{source}' is a '{Common.EnumStrings.ToWire(fetch.Type)}' rule, not a data source ('fetch').");
                return;
            }

            foreach (var needed in data.Inputs?.Entries ?? [])
            {
                if (needed.Kind == DeclaredInputKind.Fetch || rule.Inputs?.Find(needed.Name) is not { } own || !SameInput(own, needed))
                {
                    Add(DefinitionErrorCodes.RuleInput, at,
                        $"Rule '{key}' input '{input.Name}': data source '{source}' reads input '{needed.Name}', which the computation must declare the same way.");
                }
            }

            foreach (var name in data.PlaceNames)
            {
                Add(DefinitionErrorCodes.RuleInput, at, $"Rule '{key}' input '{input.Name}': data source '{source}' reads '{name}', which a computation's data source can't.");
            }
        }

        /// <summary>Whether two declared inputs read the same thing (a <c>from_runs</c> list by its fields).</summary>
        private static bool SameInput(DeclaredInput a, DeclaredInput b) =>
            a.Kind == b.Kind && a.Artifact == b.Artifact && a.Version == b.Version && a.Optional == b.Optional && a.Rule == b.Rule
            && (a.FromRuns, b.FromRuns) switch
            {
                (null, null) => true,
                ({ } x, { } y) => x.Pipeline == y.Pipeline && x.Artifact == y.Artifact && x.Window == y.Window && x.Status == y.Status
                    && x.WithOutcomes == y.WithOutcomes && x.Anchor == y.Anchor && x.CurrentOnly == y.CurrentOnly
                    && (x.Statuses ?? []).SequenceEqual(y.Statuses ?? [], StringComparer.Ordinal) && (x.Statuses is null) == (y.Statuses is null),
                _ => false,
            };
    }
}
