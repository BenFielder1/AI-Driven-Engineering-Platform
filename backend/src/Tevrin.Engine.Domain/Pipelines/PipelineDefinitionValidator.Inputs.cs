namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-509 (1.0.0, §4.120): declared inputs on guard and handler references. Each declaration has at most
/// <see cref="DeclaredInputRules.MaxInputs"/> inputs whose names are formula identifiers (<c>DEF_PARSE</c>); an artifact or
/// <c>validator_warnings</c> input names a declared artifact (<c>DEF_UNKNOWN_ARTIFACT</c>); a <c>from_runs</c> input is
/// checked as a stage's is; and each input must be one its place can supply (<c>DEF_RULE_INPUT</c>,
/// <see cref="DeclaredInputRules.Problem"/>). <c>inputs</c> on a validator or veto agent, or on a stop phrase, is
/// <c>DEF_PARSE</c>: only a guard or handler receives them.
/// </summary>
public static partial class PipelineDefinitionValidator
{
    private sealed partial class Run
    {
        private void ValidateDeclaredInputs()
        {
            foreach (var (stage, path) in _allStages)
            {
                ValidateRequirementInputs(stage, stage.Requires, path + ".requires");
                if (stage.Loop is { } loop)
                {
                    RejectLoopInputs(loop.Requires, path + ".loop.requires");
                }

                for (var j = 0; j < stage.Validate.Count; j++)
                {
                    var v = stage.Validate[j];
                    CheckDeclaredInputs(stage, InputPlace.Validate, v.Inputs, $"{path}.validate[{j}]", forGuard: v.Agent is null);
                }

                for (var b = 0; b < stage.Agents.Count; b++)
                {
                    var binding = stage.Agents[b];
                    for (var j = 0; j < binding.Validate.Count; j++)
                    {
                        var v = binding.Validate[j];
                        CheckDeclaredInputs(stage, InputPlace.Validate, v.Inputs, $"{path}.agents[{b}].validate[{j}]", forGuard: v.Agent is null);
                    }
                }

                for (var j = 0; j < stage.Veto.Count; j++)
                {
                    var v = stage.Veto[j];
                    CheckDeclaredInputs(stage, InputPlace.Veto, v.Inputs, $"{path}.veto[{j}]", forGuard: v.Guard is not null);
                }

                if (stage.Conversation?.Stop is { } stop)
                {
                    CheckDeclaredInputs(stage, InputPlace.Stop, stop.Inputs, path + ".conversation.stop", forGuard: stop.Guard is not null);
                }

                if (stage.Aggregate is { } aggregate)
                {
                    CheckDeclaredInputs(stage, InputPlace.Disagreement, aggregate.DisagreementInputs, path + ".aggregate.disagreement", forGuard: true);
                }

                CheckDeclaredInputs(stage, InputPlace.Handler, stage.HandlerInputs, path + ".handler", forGuard: true);
                if (stage.Map is { } map)
                {
                    CheckDeclaredInputs(stage, InputPlace.MapHandler, map.HandlerInputs, path + ".map.handler", forGuard: true);
                }

                if (stage.Reduce is { } reduce)
                {
                    CheckDeclaredInputs(stage, InputPlace.ReduceHandler, reduce.HandlerInputs, path + ".reduce.handler", forGuard: true);
                }
            }
        }

        private void ValidateRequirementInputs(StageDefinition stage, IReadOnlyList<StageRequirement> requires, string path)
        {
            for (var j = 0; j < requires.Count; j++)
            {
                if (requires[j] is GuardRequirement guard)
                {
                    CheckDeclaredInputs(stage, InputPlace.Requires, guard.Inputs, $"{path}[{j}]", forGuard: true);
                }
            }
        }

        /// <summary>A <c>loop.requires</c> guard can't declare inputs yet: the driver doesn't resolve them there.</summary>
        private void RejectLoopInputs(IReadOnlyList<StageRequirement> requires, string path)
        {
            for (var j = 0; j < requires.Count; j++)
            {
                if (requires[j] is GuardRequirement { Inputs: not null })
                {
                    Add(DefinitionErrorCodes.RuleInput, $"{path}[{j}].inputs", "A 'loop.requires' guard can't declare inputs; declare them on the stage's 'requires' guard.");
                }
            }
        }

        /// <summary>The declaration <paramref name="inputs"/> at <paramref name="owner"/> (<c>&lt;owner&gt;.inputs</c>);
        /// <paramref name="forGuard"/> false means the entry isn't a guard or handler, which can't declare inputs.</summary>
        private void CheckDeclaredInputs(StageDefinition stage, InputPlace place, DeclaredInputs? inputs, string owner, bool forGuard)
        {
            if (inputs is null)
            {
                return;
            }

            var path = owner + ".inputs";
            if (!forGuard)
            {
                Add(DefinitionErrorCodes.Parse, path, "Only a guard or a handler declares 'inputs'; an agent or a stop phrase reads none.");
                return;
            }

            if (inputs.Entries.Count > DeclaredInputRules.MaxInputs)
            {
                Add(DefinitionErrorCodes.Parse, path, $"At most {DeclaredInputRules.MaxInputs} inputs may be declared, not {inputs.Entries.Count}.");
            }

            foreach (var input in inputs.Entries)
            {
                var at = path + "." + input.Name;
                if (!DeclaredInputRules.NamePattern().IsMatch(input.Name))
                {
                    Add(DefinitionErrorCodes.Parse, at,
                        $"Input name '{input.Name}' must be lower-case letters, digits or '_', starting with a letter (at most 40 characters).");
                }

                switch (input.Kind)
                {
                    case DeclaredInputKind.Artifact:
                        CheckArtifactRef(input.Artifact ?? string.Empty, at + "." + DeclaredInputRules.ArtifactKey);
                        break;
                    case DeclaredInputKind.ValidatorWarnings:
                        CheckArtifactRef(input.Artifact ?? string.Empty, at + "." + DeclaredInputRules.ValidatorWarningsKey);
                        break;
                    case DeclaredInputKind.ParseError:
                        CheckArtifactRef(input.Artifact ?? string.Empty, at + "." + DeclaredInputRules.ParseErrorKey);
                        break;
                    case DeclaredInputKind.FromRuns when input.FromRuns is { } runs:
                        CheckFromRuns(runs, at + "." + DeclaredInputRules.FromRunsKey);
                        break;
                }

                if (DeclaredInputRules.Problem(place, input, stage, definition) is { } problem)
                {
                    Add(DefinitionErrorCodes.RuleInput, at, problem);
                }
            }
        }
    }
}
