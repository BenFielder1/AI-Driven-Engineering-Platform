using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Llm;

/// <summary>FR-609 (1.1.0): the LLM choice an engine agent's definition carries. Pure.</summary>
public static class AgentLlmChoices
{
    /// <summary>
    /// The agent's own choice: its <c>provider</c> and <c>model</c>; a <c>model</c> alone (saved before 1.1.0) matched to its
    /// provider by the model catalog; else <c>null</c> (the project default, or a model the catalog doesn't know, which runs
    /// on the project's provider as before).
    /// </summary>
    public static LlmChoice? Of(AgentStageDefinition agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return LlmResolutionRules.Saved(agent.Provider, agent.Model, m => ModelCatalog.Find(m)?.Provider).Choice;
    }

    /// <summary>
    /// FR-609: the choice <paramref name="agent"/> runs on in <paramref name="definition"/>: its own (<see cref="Of"/>), else,
    /// when it names no model (a validator, veto, judge or branch binding of a pack saved before 1.1.0, whose bindings
    /// carry no model), the choice of the stage agent with the same key, so a binding follows its own agent. Read at run
    /// time, so compiled definitions and their hashes don't change.
    /// </summary>
    public static LlmChoice? For(PipelineDefinition definition, AgentStageDefinition agent)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(agent);
        if (Of(agent) is { } own)
        {
            return own;
        }

        return agent.Model is null
            ? definition.AllStages.Select(s => s.Agent).OfType<AgentStageDefinition>()
                .Where(a => string.Equals(a.Key, agent.Key, StringComparison.Ordinal))
                .Select(Of)
                .FirstOrDefault(c => c is not null)
            : null;
    }

    /// <summary>Every agent a definition can run (stage agents, <c>agents:</c> bindings and branch stages), once per key,
    /// with its choice (FR-610's check).</summary>
    public static IReadOnlyList<(string Agent, LlmChoice? Choice)> AllOf(PipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var result = new List<(string, LlmChoice?)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stage in definition.AllStages)
        {
            if (stage.Agent is { } agent && seen.Add(agent.Key))
            {
                result.Add((agent.Key, For(definition, agent)));
            }

            foreach (var binding in stage.Agents.Where(b => !string.IsNullOrEmpty(b.Key) && seen.Add(b.Key)))
            {
                result.Add((binding.Key, For(definition, new AgentStageDefinition(binding.Key, null, binding.Model, [], binding.JobType) { Provider = binding.Provider })));
            }
        }

        return result;
    }
}
