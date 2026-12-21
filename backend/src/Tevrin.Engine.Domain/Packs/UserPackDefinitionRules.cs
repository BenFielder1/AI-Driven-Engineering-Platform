using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-465, §4.105 (1.0.0): the extra rules a user pack's pipeline follows, on top of the definition validator
/// (<see cref="PipelineDefinitionValidator"/>). Pure; returns every problem, each a <see cref="DefinitionError"/> with a
/// <c>DEF_USER_PACK_*</c> code and the YAML path of the stage or field (<c>stages[1].validate[0].guard</c>; branch stages
/// as <c>stages[2].parallel.branches[0][1]</c>), as the definition validator's are.
/// <list type="bullet">
/// <item><c>DEF_USER_PACK_CODE</c>: a guard or a handler anywhere, except (FR-622, FR-624) a project copy's own official
/// pack's built-ins, <see cref="OfficialPackNames.KeptBuiltIns"/> (<c>handler</c>, <c>handlers</c>, a <c>guard</c> in
/// <c>requires</c> (also a loop's), <c>validate</c> (also an <c>agents:</c> binding's), <c>veto</c>,
/// <c>conversation.stop</c> or <c>aggregate.disagreement</c>, <c>map.handler</c>, <c>reduce.handler</c>).</item>
/// <item><c>DEF_USER_PACK_REFERENCE</c>: a tool, agent prompt or artefact the pack doesn't own; a tool a stage offers an
/// agent whose component doesn't list it (FR-453); a pipeline id other than the expected one, or an official one.</item>
/// <item><c>DEF_USER_PACK_FIELD</c>: a stage agent's <c>job_type</c> other than <c>agent.run</c>, <c>enqueue_on_enter</c>,
/// <c>settings</c>, <c>concurrency.exclusive</c>, <c>status_changes</c>.</item>
/// <item><c>DEF_USER_PACK_LIMIT</c>: the limits below.</item>
/// </list>
/// The rule references (<c>rule:</c>, <c>compute:</c>, <c>fetch:</c>, §4.120) are allowed: the definition validator checks
/// that they name the pack's own rules (<c>DEF_USER_PACK_REFERENCE</c> otherwise).
/// </summary>
public static class UserPackDefinitionRules
{
    /// <summary>§4.105: stages, counting branch stages.</summary>
    public const int MaxStages = 60;
    public const int MaxMapItems = 200;
    public const int MaxMapParallel = 8;
    public const int MaxConversationTurns = 40;
    public const int MaxRevisions = 20;
    public const int MaxInvalidAttempts = 5;

    public static IReadOnlyList<DefinitionError> Validate(PipelineDefinition definition, UserPackScope scope)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(scope);
        return new Run(definition, scope).Execute();
    }

    private sealed class Run(PipelineDefinition definition, UserPackScope scope)
    {
        private readonly List<DefinitionError> _errors = [];
        private readonly HashSet<string> _agents = new(scope.Agents, StringComparer.Ordinal);
        private readonly HashSet<string> _templates = new(scope.ArtifactTemplates, StringComparer.Ordinal);
        private readonly HashSet<string> _tools = new(scope.Tools, StringComparer.Ordinal);
        private readonly HashSet<string> _officialGuards = new(scope.Official.Guards, StringComparer.Ordinal);
        private readonly HashSet<string> _officialHandlers = new(scope.Official.Handlers, StringComparer.Ordinal);
        private readonly HashSet<string> _officialTools = new(scope.Official.Tools, StringComparer.Ordinal);
        private readonly HashSet<string> _officialPipelines = new(scope.Official.PipelineIds, StringComparer.Ordinal);
        private readonly HashSet<string> _keptBuiltIns = new(scope.Official.KeptBuiltIns, StringComparer.Ordinal);

        public List<DefinitionError> Execute()
        {
            CheckHeader();
            var stages = StagesWithPaths();
            if (stages.Count > MaxStages)
            {
                Add(DefinitionErrorCodes.UserPackLimit, "stages",
                    $"A user pack's pipeline can have at most {MaxStages} stages, counting branch stages; this one has {stages.Count}.");
            }

            foreach (var (stage, path) in stages)
            {
                CheckCode(stage, path);
                CheckReferences(stage, path);
                CheckFields(stage, path);
                CheckLimits(stage, path);
            }

            return _errors;
        }

        private void CheckHeader()
        {
            if (_officialPipelines.Contains(definition.Pipeline))
            {
                Add(DefinitionErrorCodes.UserPackReference, "pipeline", $"'{definition.Pipeline}' is an official pipeline id.");
            }
            else if (!string.Equals(definition.Pipeline, scope.PipelineId, StringComparison.Ordinal))
            {
                Add(DefinitionErrorCodes.UserPackReference, "pipeline", $"The pipeline id must be '{scope.PipelineId}', not '{definition.Pipeline}'.");
            }

            foreach (var artifact in definition.Artifacts)
            {
                if (!_templates.Contains(artifact.Key))
                {
                    Add(DefinitionErrorCodes.UserPackReference, $"artifacts.{artifact.Key}",
                        $"'{artifact.Key}' isn't one of this pack's artefact templates.");
                }
            }

            if (definition.Settings.Count > 0)
            {
                Add(DefinitionErrorCodes.UserPackField, "settings", "A user pack can't declare 'settings'.");
            }

            if (definition.Concurrency.Exclusive.Count > 0)
            {
                Add(DefinitionErrorCodes.UserPackField, "concurrency.exclusive", "A user pack can't declare exclusive jobs.");
            }

            if (definition.StatusChanges.Count > 0)
            {
                Add(DefinitionErrorCodes.UserPackField, "status_changes", "A user pack can't declare 'status_changes'.");
            }

            if (definition.Limits is { Revisions: > MaxRevisions } limits)
            {
                Add(DefinitionErrorCodes.UserPackLimit, "limits.revisions",
                    $"'limits.revisions' can be at most {MaxRevisions} in a user pack, not {limits.Revisions}.");
            }
        }

        // ---- DEF_USER_PACK_CODE ----

        private void CheckCode(StageDefinition stage, string path)
        {
            if (stage.Handler is { } handler)
            {
                Handler(handler, path + ".handler");
            }

            for (var i = 0; i < stage.Handlers.Count; i++)
            {
                Handler(stage.Handlers[i], $"{path}.handlers[{i}]");
            }

            Requirements(stage.Requires, path + ".requires");
            Validations(stage.Validate, path + ".validate");
            for (var i = 0; i < stage.Veto.Count; i++)
            {
                if (stage.Veto[i].Guard is { } guard)
                {
                    Guard(guard, $"{path}.veto[{i}].guard");
                }
            }

            if (stage.Conversation?.Stop?.Guard is { } stopGuard)
            {
                Guard(stopGuard, path + ".conversation.stop.guard");
            }

            if (stage.Aggregate?.DisagreementGuard is { } disagreement)
            {
                Guard(disagreement, path + ".aggregate.disagreement.guard");
            }

            if (stage.Map?.Handler is { } mapHandler)
            {
                Handler(mapHandler, path + ".map.handler");
            }

            if (stage.Reduce?.Handler is { } reduceHandler)
            {
                Handler(reduceHandler, path + ".reduce.handler");
            }

            if (stage.Loop is { } loop)
            {
                Requirements(loop.Requires, path + ".loop.requires");
            }

            for (var j = 0; j < stage.Agents.Count; j++)
            {
                Validations(stage.Agents[j].Validate, $"{path}.agents[{j}].validate");
            }
        }

        private void Requirements(IReadOnlyList<StageRequirement> requires, string path)
        {
            for (var i = 0; i < requires.Count; i++)
            {
                if (requires[i] is GuardRequirement guard)
                {
                    Guard(guard.Guard, $"{path}[{i}].guard");
                }
            }
        }

        private void Validations(IReadOnlyList<StageValidation> validate, string path)
        {
            for (var i = 0; i < validate.Count; i++)
            {
                if (validate[i].Guard is { } guard)
                {
                    Guard(guard, $"{path}[{i}].guard");
                }
            }
        }

        private void Guard(string name, string path)
        {
            if (_keptBuiltIns.Contains(name))
            {
                return; // FR-622, FR-624: a project copy keeps its official pack's built-ins.
            }

            var official = _officialGuards.Contains(name) ? " (an official pack's guard)" : string.Empty;
            Add(DefinitionErrorCodes.UserPackCode, path,
                $"A user pack can't name the guard '{name}'{official}. Use a validator agent or a phrase instead.");
        }

        private void Handler(string name, string path)
        {
            if (RuleHandlers.IsRule(name))
            {
                return; // FR-515, FR-516: compute: and fetch: name the pack's own rules (checked by the definition validator).
            }

            if (_keptBuiltIns.Contains(name))
            {
                return; // FR-622, FR-624: a project copy keeps its official pack's built-ins.
            }

            var official = _officialHandlers.Contains(name) ? " (an official pack's handler)" : string.Empty;
            Add(DefinitionErrorCodes.UserPackCode, path,
                $"A user pack can't name the handler '{name}'{official}. Use an agent instead.");
        }

        // ---- DEF_USER_PACK_REFERENCE ----

        private void CheckReferences(StageDefinition stage, string path)
        {
            if (stage.Agent is { } agent)
            {
                Prompt(agent.Key, agent.Prompt, path + ".agent");
                Tools(agent.Prompt ?? agent.Key, agent.Tools, path + ".agent.tools");
            }

            for (var j = 0; j < stage.Agents.Count; j++)
            {
                var binding = stage.Agents[j];
                Prompt(binding.Key, binding.Prompt, $"{path}.agents[{j}]");
                Tools(binding.Prompt ?? binding.Key, binding.Tools, $"{path}.agents[{j}].tools");
            }
        }

        /// <summary>The agent's prompt is <c>prompt</c>, else the prompt of its <c>key</c>: either way one of the pack's
        /// agents.</summary>
        private void Prompt(string key, string? prompt, string path)
        {
            var name = prompt ?? key;
            if (!string.IsNullOrEmpty(name) && !_agents.Contains(name))
            {
                Add(DefinitionErrorCodes.UserPackReference, path + (prompt is null ? ".key" : ".prompt"),
                    $"'{name}' isn't one of this pack's agents.");
            }
        }

        /// <summary>The pack's own tools, each listed by the agent component <paramref name="agent"/> (FR-453).</summary>
        private void Tools(string agent, IReadOnlyList<string> tools, string path)
        {
            for (var k = 0; k < tools.Count; k++)
            {
                var tool = tools[k];
                if (_tools.Contains(tool))
                {
                    if (scope.AgentTools.TryGetValue(agent, out var allowed) && !allowed.Contains(tool, StringComparer.Ordinal))
                    {
                        Add(DefinitionErrorCodes.UserPackReference, $"{path}[{k}]",
                            $"The agent '{agent}' doesn't list the tool '{tool}'. Add it to the agent's tools first.");
                    }

                    continue;
                }

                var message = _officialTools.Contains(tool)
                    ? $"'{tool}' is an official pack's tool; a user pack calls only its own tools."
                    : $"'{tool}' isn't one of this pack's tools.";
                Add(DefinitionErrorCodes.UserPackReference, $"{path}[{k}]", message);
            }
        }

        // ---- DEF_USER_PACK_FIELD ----

        private void CheckFields(StageDefinition stage, string path)
        {
            // An agents: binding's job_type isn't checked here: the definition validator requires one per binding, unique
            // and other than agent.run (D-0.7.0-42), so a user pack's validator, fan-out, map and conversation agents need
            // one. Which values a user pack's bindings get is the pack source's (FR-464).
            if (stage.Agent is { } agent)
            {
                JobType(agent.JobType, path + ".agent.job_type");
            }

            if (stage.EnqueueOnEnter is not null)
            {
                Add(DefinitionErrorCodes.UserPackField, path + ".enqueue_on_enter", "A user pack can't use 'enqueue_on_enter'.");
            }
        }

        /// <summary>Agents run as <c>agent.run</c>, the loader's default; a user pack names no other job type.</summary>
        private void JobType(string jobType, string path)
        {
            if (!string.IsNullOrEmpty(jobType) && !string.Equals(jobType, EngineJobTypes.AgentRun, StringComparison.Ordinal))
            {
                Add(DefinitionErrorCodes.UserPackField, path, $"A user pack's agents run as '{EngineJobTypes.AgentRun}', not '{jobType}'.");
            }
        }

        // ---- DEF_USER_PACK_LIMIT ----

        private void CheckLimits(StageDefinition stage, string path)
        {
            if (stage.Map is { } map)
            {
                Limit(map.MaxItems, MaxMapItems, path + ".map.max_items", "map.max_items");
                Limit(map.MaxParallel, MaxMapParallel, path + ".map.max_parallel", "map.max_parallel");
            }

            if (stage.Conversation is { } conversation)
            {
                Limit(conversation.TurnLimit, MaxConversationTurns, path + ".conversation.max_turns", "conversation.max_turns");
            }

            if (stage.OnInvalid is { } onInvalid)
            {
                Limit(onInvalid.MaxAttempts, MaxInvalidAttempts, path + ".on_invalid.max_attempts", "on_invalid.max_attempts");
            }

            for (var j = 0; j < stage.Agents.Count; j++)
            {
                if (stage.Agents[j].OnInvalid is { } bindingInvalid)
                {
                    Limit(bindingInvalid.MaxAttempts, MaxInvalidAttempts, $"{path}.agents[{j}].on_invalid.max_attempts", "on_invalid.max_attempts");
                }
            }
        }

        private void Limit(int value, int max, string path, string name)
        {
            if (value > max)
            {
                Add(DefinitionErrorCodes.UserPackLimit, path, $"'{name}' can be at most {max} in a user pack, not {value}.");
            }
        }

        // ---- helpers ----

        /// <summary>Every stage with its YAML path, each parallel group followed by its branch stages (as the definition
        /// validator walks them).</summary>
        private List<(StageDefinition Stage, string Path)> StagesWithPaths()
        {
            var list = new List<(StageDefinition, string)>();
            for (var i = 0; i < definition.Stages.Count; i++)
            {
                AddWithBranches(list, definition.Stages[i], $"stages[{i}]");
            }

            return list;
        }

        private static void AddWithBranches(List<(StageDefinition, string)> list, StageDefinition stage, string path)
        {
            list.Add((stage, path));
            if (stage.Parallel is not { } parallel)
            {
                return;
            }

            for (var b = 0; b < parallel.Branches.Count; b++)
            {
                for (var k = 0; k < parallel.Branches[b].Count; k++)
                {
                    AddWithBranches(list, parallel.Branches[b][k], $"{path}.parallel.branches[{b}][{k}]");
                }
            }
        }

        private void Add(string code, string path, string message) => _errors.Add(new DefinitionError(code, path, message));
    }
}
