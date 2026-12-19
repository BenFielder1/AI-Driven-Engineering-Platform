using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Domain.Projects;

/// <summary>An agent's choice as a request sends it (<c>agents.&lt;key&gt;</c>), before validation.</summary>
public sealed record AgentChoiceCandidate(string Agent, LlmProvider? Provider, string? Model);

/// <summary>
/// FR-606–FR-608, §4.132 (1.1.0): rules for the agents' own choices in a project's LLM settings (<c>PATCH …/settings/llm</c>
/// <c>agents</c> and the wizard's advanced section). Pure.
/// </summary>
public static class LlmAgentSettingsRules
{
    /// <summary>The longest model id an agent's choice may name.</summary>
    public const int ModelMaxLength = 200;

    /// <summary>
    /// The shape of sent choices: only a Build project's settable agents (<see cref="AgentModelRules.SettableAgents"/>; an
    /// engine project has none, FR-608), each with a provider and a non-blank model of at most
    /// <see cref="ModelMaxLength"/> characters (<c>VALIDATION</c>); then every chosen provider is enabled
    /// (<c>LLM_PROVIDER_UNAVAILABLE</c>). <c>null</c> entries mean "use the project default" and are dropped.
    /// </summary>
    public static Result<IReadOnlyDictionary<string, LlmChoice>> Validate(
        IReadOnlyList<AgentChoiceCandidate> candidates, bool buildProject, Func<LlmProvider, bool> enabled, string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(enabled);
        var problems = new List<string>();
        var choices = new Dictionary<string, LlmChoice>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            var path = $"{prefix}agents.{candidate.Agent}";
            if (!buildProject)
            {
                problems.Add($"{path}: An engine project's agents choose their model in the pack, not here.");
                continue;
            }

            if (!AgentModelRules.SettableAgents.Contains(candidate.Agent, StringComparer.Ordinal))
            {
                problems.Add($"{path}: Not an agent with its own model ({string.Join(", ", AgentModelRules.SettableAgents)}).");
                continue;
            }

            if (candidate.Provider is null && candidate.Model is null)
            {
                continue; // use the project default
            }

            if (candidate.Provider is not { } provider)
            {
                problems.Add($"{path}.provider: Choose a provider for the model.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(candidate.Model))
            {
                problems.Add($"{path}.model: Choose a model, or use the project default.");
                continue;
            }

            if (candidate.Model.Trim().Length > ModelMaxLength)
            {
                problems.Add($"{path}.model: A model id can't be longer than {ModelMaxLength} characters.");
                continue;
            }

            choices[candidate.Agent] = new LlmChoice(provider, candidate.Model.Trim());
        }

        if (problems.Count > 0)
        {
            return Result.Failure<IReadOnlyDictionary<string, LlmChoice>>(new DomainError(ErrorCodes.Validation, "The LLM settings are invalid.") { Details = problems });
        }

        foreach (var choice in choices.Values.Where(c => !enabled(c.Provider)))
        {
            return Result.Failure<IReadOnlyDictionary<string, LlmChoice>>(LlmProviderRules.Unavailable(choice.Provider, null));
        }

        return Result.Success<IReadOnlyDictionary<string, LlmChoice>>(choices);
    }

    /// <summary>
    /// FR-607, FR-610 (§6: <c>PROVIDER_NOT_CONFIGURED → 409</c>, <c>MODEL_UNAVAILABLE → 409</c>): the agents' choices as they
    /// will be stored can run: each provider has a usable connection after the update (<paramref name="hasConnection"/>:
    /// bound, an allowed system key, or none needed), and no newly chosen model (<paramref name="changed"/>) is past its
    /// retirement date on <paramref name="today"/>.
    /// </summary>
    public static Result CheckUsable(
        IReadOnlyDictionary<string, LlmChoice> choices,
        IReadOnlySet<string> changed,
        Func<LlmProvider, bool> hasConnection,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(hasConnection);
        var resolutions = choices
            .Select(c => (c.Key, new LlmResolution(c.Value, LlmResolutionRule.ProjectAgentChoice, hasConnection(c.Value.Provider))))
            .ToList();
        var missing = LlmResolutionRules.CheckStart(resolutions, today, _ => null, AgentModelRules.Title);
        if (missing is not null)
        {
            return Result.Failure(missing);
        }

        var retired = LlmResolutionRules.CheckStart(
            [.. resolutions.Where(r => changed.Contains(r.Key)).Select(r => (r.Key, r.Item2 with { HasConnection = true }))],
            today,
            c => ModelCatalog.Find(c.Provider, c.Model)?.RetiresOn,
            AgentModelRules.Title);
        return retired is null ? Result.Success() : Result.Failure(retired);
    }

    /// <summary>
    /// 1.1.x compatibility (§6): the old <c>modelsByAgent</c> map (agent → model, <c>null</c>: the default) as choices on the
    /// project's provider <paramref name="provider"/>.
    /// </summary>
    public static IReadOnlyList<AgentChoiceCandidate> FromLegacy(IReadOnlyList<(string Agent, string? Model)> models, LlmProvider provider)
    {
        ArgumentNullException.ThrowIfNull(models);
        return [.. models.Select(m => m.Model is null ? new AgentChoiceCandidate(m.Agent, null, null) : new AgentChoiceCandidate(m.Agent, provider, m.Model))];
    }
}
