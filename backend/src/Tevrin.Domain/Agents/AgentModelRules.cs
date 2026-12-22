using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Domain.Agents;

/// <summary>
/// FR-606, FR-607 (1.1.0), §4.132 rule 1: the provider and model a Build (SDLC) agent runs on. Every agent uses the
/// project default unless a user chose a provider and model for it in the project settings; there are no configured
/// per-agent defaults (they amended 0.1.0 FR-22). <see cref="ModelKey"/> maps <see cref="SdlcAgents.BuildFix"/> to the
/// <see cref="SdlcAgents.CodeReview"/> choice (D-0.6.1-17).
/// </summary>
public static class AgentModelRules
{
    /// <summary>FR-607: the agents a Build project's settings give a choice of their own (the wizard's advanced section and
    /// Settings → LLM), in display order. <c>build_fix</c> follows <c>code_review</c>; the Repository Analyst and tracker
    /// import follow the project default (tracker import runs as <c>idea_refinement</c>).</summary>
    public static IReadOnlyList<string> SettableAgents { get; } =
    [
        SdlcAgents.IdeaRefinement,
        SdlcAgents.SpecGenerator,
        SdlcAgents.PlanGenerator,
        SdlcAgents.CodeGenerator,
        SdlcAgents.CodeReview,
        SdlcAgents.StackAnalyst,
        SdlcAgents.StackAdvisor,
    ];

    /// <summary>
    /// The key an agent's choice is stored under: its key, except <c>build_fix</c>, which uses the <c>code_review</c>
    /// choice (D-0.6.1-17, §4.132 rule 1).
    /// </summary>
    public static string ModelKey(string agent) => agent == SdlcAgents.BuildFix ? SdlcAgents.CodeReview : agent;

    /// <summary>FR-607: the agent's own choice in <paramref name="choices"/> (by <see cref="ModelKey"/>), or <c>null</c>.</summary>
    public static LlmChoice? OwnChoice(string agent, IReadOnlyDictionary<string, LlmChoice>? choices) =>
        choices is not null && choices.TryGetValue(ModelKey(agent), out var own) && !string.IsNullOrWhiteSpace(own.Model)
            ? own with { Model = own.Model.Trim() }
            : null;

    /// <summary>
    /// §4.132 rule 1, then rule 4: the agent's own choice, else the project default (<paramref name="provider"/>,
    /// <paramref name="defaultModel"/>). <paramref name="hasConnection"/> says whether the project has a usable connection for
    /// a provider; without one (an own choice or the default) the start is refused (<see cref="LlmResolution.Refuses"/>).
    /// </summary>
    public static LlmResolution Resolve(
        string agent,
        LlmProvider provider,
        string defaultModel,
        IReadOnlyDictionary<string, LlmChoice>? choices,
        Func<LlmProvider, bool> hasConnection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultModel);
        return LlmResolutionRules.Resolve(
            LlmProjectScope.Build, OwnChoice(agent, choices), new LlmChoice(provider, defaultModel.Trim()), hasConnection, _ => true);
    }

    /// <summary>
    /// 1.1.x compatibility of <c>modelsByAgent</c> (§6): the choices as a model per agent, for the agents whose provider is
    /// the project's (a choice on another provider can't be told apart from a model of the default one, so it isn't listed).
    /// </summary>
    public static IReadOnlyDictionary<string, string> LegacyModels(IReadOnlyDictionary<string, LlmChoice> choices, LlmProvider provider)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return choices.Where(c => c.Value.Provider == provider).ToDictionary(c => c.Key, c => c.Value.Model, StringComparer.Ordinal);
    }

    /// <summary>The Build agents a start runs (FR-610's check): every agent with its own setting plus <c>build_fix</c> for
    /// a whole run, or the named ones. Not the Stack Advisor: it only runs for a new project (FR-641), checked where it starts.</summary>
    public static IReadOnlyList<string> AgentsOfRun { get; } = [.. SettableAgents.Where(a => a != SdlcAgents.StackAdvisor), SdlcAgents.BuildFix];

    /// <summary>
    /// FR-610: the Build agents entering <paramref name="entered"/> starts: the entered stage's agent and its bound agents
    /// when the stage queues work on entry (<c>enqueue_on_enter</c>: specification, planning, review), else none (execution
    /// and refinement are started by the user, release runs no agent).
    /// </summary>
    public static IReadOnlyList<string> AgentsEntering(Engine.Domain.Pipelines.PipelineDefinition definition, Lifecycle.Phase entered)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var stage = Lifecycle.SdlcStages.Stage(definition, entered);
        if (stage.EnqueueOnEnter is null)
        {
            return [];
        }

        IEnumerable<string> keys = stage.Agent is { } agent ? [agent.Key, .. stage.Agents.Select(b => b.Key)] : stage.Agents.Select(b => b.Key);
        return [.. keys.Where(k => AgentsOfRun.Contains(k, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>An agent's title for messages (<c>code_review</c> → <c>Code review</c>).</summary>
    public static string Title(string agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        var words = agent.Replace('_', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }
}
