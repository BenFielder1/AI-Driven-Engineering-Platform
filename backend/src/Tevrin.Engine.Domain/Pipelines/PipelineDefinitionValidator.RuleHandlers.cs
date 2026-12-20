using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-515, FR-516 (1.0.0, §4.120): <c>compute: &lt;key&gt;</c> and <c>fetch: &lt;key&gt;</c> where a handler is named (a
/// handler stage, a follow-up stage, <c>map</c>, <c>reduce</c>). The rule must be one of the pack's that parses
/// (<c>DEF_RULE_INPUT</c>; a missing one <see cref="PackCatalog.UnknownRuleCode"/>) and of the named type; each input it
/// declares one the place can supply; the place names it reads (<see cref="RuleScopeNames"/>) the place's own
/// (<c>item</c>, <c>index</c> in a map; <c>items</c> in a reduce); a computation that waits (<c>wait_when</c>) only on a
/// follow-up stage, and one that records outcomes not in a map or reduce, each metric declared (<c>outcomes:</c>). A pipeline has at most
/// <see cref="RuleHandlers.MaxFetchStages"/> data sources. Each failure is <c>DEF_RULE_INPUT</c> at the reference.
/// </summary>
public static partial class PipelineDefinitionValidator
{
    private sealed partial class Run
    {
        /// <summary>A registered handler, or (FR-515, FR-516) a rule reference, which <see cref="ValidateRuleHandlers"/>
        /// checks.</summary>
        private bool IsKnownHandler(string handler) => _handlers.Contains(handler) || RuleHandlers.IsRule(handler);

        private void ValidateRuleHandlers()
        {
            var fetches = 0;
            var followUps = definition.FollowUps.Select(f => f.Stage).ToHashSet(StringComparer.Ordinal);
            foreach (var (stage, path) in _allStages)
            {
                foreach (var (type, key, place, at) in RuleHandlers.Of(stage, path))
                {
                    if (type == UserPackRuleType.Fetch && ++fetches == RuleHandlers.MaxFetchStages + 1)
                    {
                        Add(DefinitionErrorCodes.RuleInput, at, $"A pipeline has at most {RuleHandlers.MaxFetchStages} data source ('fetch') stages.");
                    }

                    CheckRuleHandler(stage, type, key, place, at, followUps.Contains(stage.Id));
                }
            }
        }

        private void CheckRuleHandler(StageDefinition stage, UserPackRuleType type, string key, InputPlace place, string path, bool followUp)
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

            if (rule.Type != type)
            {
                Add(DefinitionErrorCodes.RuleInput, path,
                    $"Rule '{key}' is a '{Common.EnumStrings.ToWire(rule.Type)}' rule; '{RuleHandlers.KeyOf(type)}:' names a '{Common.EnumStrings.ToWire(type)}' rule.");
                return;
            }

            CheckRuleInputs(stage, key, rule, place, path);
            var placeNames = rule switch
            {
                ComputeRule c => c.PlaceNames,
                FetchRule f => f.PlaceNames,
                RenderRule r => r.PlaceNames,
                _ => [],
            };
            foreach (var name in placeNames.Where(n => !Supplies(place, n)))
            {
                Add(DefinitionErrorCodes.RuleInput, path,
                    $"Rule '{key}' reads '{name}', which only a {(name == RuleScopeNames.Items ? "'reduce'" : "'map'")} supplies.");
            }

            // FR-618: a template rule writes Markdown or text, so the stage's own output can't be a JSON artifact.
            if (rule is RenderRule && place == InputPlace.Handler && definition.FindArtifact(stage.Output) is { Format: ArtifactFormat.Json } json)
            {
                Add(DefinitionErrorCodes.RuleInput, path,
                    $"Rule '{key}' writes a Markdown or text document, but stage '{stage.Id}' outputs '{json.Key}', a JSON artifact.");
            }

            if (rule is ComputeRule compute)
            {
                if (compute.WaitWhen is not null && !(followUp && place == InputPlace.Handler))
                {
                    Add(DefinitionErrorCodes.RuleInput, path,
                        $"Rule '{key}' waits ('wait_when'), which only a follow-up stage can do; stage '{stage.Id}' isn't one.");
                }

                if (compute.Outcomes.Count > 0 && place != InputPlace.Handler)
                {
                    Add(DefinitionErrorCodes.RuleInput, path, $"Rule '{key}' records outcomes, which a map item or reduce step can't.");
                }

                // FR-395: each outcome's metric is one the definition declares (a metric named twice is refused at save).
                foreach (var metric in compute.Outcomes.Select(o => o.Metric).Distinct(StringComparer.Ordinal).Where(m => definition.FindOutcome(m) is null))
                {
                    Add(DefinitionErrorCodes.RuleInput, path, $"Rule '{key}' records metric '{metric}', which this definition's 'outcomes:' doesn't declare.");
                }
            }
        }

        private static bool Supplies(InputPlace place, string name) => name switch
        {
            RuleScopeNames.Items => place == InputPlace.ReduceHandler,
            _ => place == InputPlace.MapHandler,
        };
    }
}
