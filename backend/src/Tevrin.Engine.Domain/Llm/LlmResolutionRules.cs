using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Domain.Llm;

/// <summary>§4.132: which rule applies to a project's agents.</summary>
public enum LlmProjectScope
{
    /// <summary>Rule 1: a Build project; an agent's own choice in the project settings.</summary>
    Build = 0,

    /// <summary>Rule 2: an engine project running its own pack (or a copy); an agent's own choice in the pack.</summary>
    OwnPack = 1,

    /// <summary>Rule 3: an engine project running an installed pack (<c>use</c>, the official packs) or an app workspace;
    /// an agent's choice applies only when it can be honoured, else the default.</summary>
    Installed = 2,
}

/// <summary>§4.132: the rule that chose a run's provider and model.</summary>
public enum LlmResolutionRule
{
    /// <summary>Rule 1: the agent's own choice in the Build project's settings.</summary>
    ProjectAgentChoice = 1,

    /// <summary>Rule 2: the agent's own choice in the project's own pack.</summary>
    PackAgentChoice = 2,

    /// <summary>Rule 3: an installed pack's (or app run's) agent choice the binding can honour.</summary>
    OfferedAgentChoice = 3,

    /// <summary>Rule 4: the project's (or app binding's) default provider and model.</summary>
    ProjectDefault = 4,
}

/// <summary>§4.132: the provider and model an agent runs on, the rule that chose them, and whether the project has a usable
/// connection for that provider (FR-610: without one the start is refused).</summary>
public sealed record LlmResolution(LlmChoice Choice, LlmResolutionRule Rule, bool HasConnection)
{
    /// <summary>FR-610: no usable connection for the provider the agent would run on refuses the start. Rules 1 and 2 never
    /// fall back in silence, and the project default (rule 4) without a connection refuses too (a provider that needs no key,
    /// such as Ollama or Fake, is always usable). Rule 3 only applies with a connection.</summary>
    public bool Refuses => !HasConnection;
}

/// <summary>FR-610: an agent a run start is refused for, with the provider and model it would run on.</summary>
public sealed record AgentLlmProblem(string Agent, LlmProvider Provider, string Model);

/// <summary>FR-609: a pack agent's saved LLM choice as the editor shows it: the choice (provider and model), or none (the
/// project default), and a warning when a model saved before 1.1.0 isn't in the catalog, so no provider could be matched.</summary>
public sealed record SavedAgentLlm(LlmChoice? Choice, string? Model, string? Warning);

/// <summary>
/// §4.132, FR-606–FR-610: choosing the provider, model and connection an agent runs on. Pure. First match wins:
/// <list type="number">
/// <item>Build: the agent's own choice in the project settings (the host maps <c>build_fix</c> to <c>code_review</c>).</item>
/// <item>Engine, own pack or copy: the agent's own choice in the pack.</item>
/// <item>Engine, installed pack; app workspace: the agent's choice, if the project or app binding has a usable connection
/// for that provider and its catalog or key offers the model; otherwise rule 4.</item>
/// <item>Any: the project's (or app binding's) default provider and model.</item>
/// </list>
/// The connection is the one the project binds for that provider. In rules 1 and 2 a missing connection refuses the start
/// (<c>PROVIDER_NOT_CONFIGURED</c>); it never falls back in silence.
/// </summary>
public static class LlmResolutionRules
{
    /// <summary>§4.132: the agent's provider and model.</summary>
    /// <param name="scope">Which rule applies to the project.</param>
    /// <param name="agentChoice">The agent's own choice, or <c>null</c> (use the default).</param>
    /// <param name="projectDefault">The project's (or app binding's) default provider and model.</param>
    /// <param name="hasConnection">Whether the project or binding has a usable connection for a provider (a bound key, an
    /// allowed system key, or a provider that needs none, and the provider is enabled).</param>
    /// <param name="offers">Rule 3: whether the provider's catalog or the key offers the model.</param>
    public static LlmResolution Resolve(
        LlmProjectScope scope,
        LlmChoice? agentChoice,
        LlmChoice projectDefault,
        Func<LlmProvider, bool> hasConnection,
        Func<LlmChoice, bool> offers)
    {
        ArgumentNullException.ThrowIfNull(projectDefault);
        ArgumentNullException.ThrowIfNull(hasConnection);
        ArgumentNullException.ThrowIfNull(offers);
        if (agentChoice is { } own && !string.IsNullOrWhiteSpace(own.Model))
        {
            var choice = own with { Model = own.Model.Trim() };
            switch (scope)
            {
                case LlmProjectScope.Build:
                    return new LlmResolution(choice, LlmResolutionRule.ProjectAgentChoice, hasConnection(choice.Provider));
                case LlmProjectScope.OwnPack:
                    return new LlmResolution(choice, LlmResolutionRule.PackAgentChoice, hasConnection(choice.Provider));
                default:
                    if (hasConnection(choice.Provider) && offers(choice))
                    {
                        return new LlmResolution(choice, LlmResolutionRule.OfferedAgentChoice, HasConnection: true);
                    }

                    break;
            }
        }

        return new LlmResolution(projectDefault, LlmResolutionRule.ProjectDefault, hasConnection(projectDefault.Provider));
    }

    /// <summary>
    /// FR-610: the refusal of a run start, or <c>null</c>. First <c>PROVIDER_NOT_CONFIGURED</c>, naming every agent whose
    /// provider (its own choice, or the project default) has no usable connection, and that provider; then <c>MODEL_UNAVAILABLE</c>, naming every agent
    /// whose model is past its retirement date on <paramref name="today"/> (§4.133, <see cref="ModelCatalogRules.RetirementOf"/>).
    /// </summary>
    /// <param name="agents">Each agent the run may start, with its resolution (once per agent key).</param>
    /// <param name="today">The UTC day of the start.</param>
    /// <param name="retiresOn">The retirement date of a model of a provider, or <c>null</c> (none known).</param>
    /// <param name="agentTitle">The agent's title for the message (its key when it has none).</param>
    public static DomainError? CheckStart(
        IReadOnlyList<(string Agent, LlmResolution Resolution)> agents,
        DateOnly today,
        Func<LlmChoice, DateOnly?> retiresOn,
        Func<string, string>? agentTitle = null)
    {
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(retiresOn);
        var title = agentTitle ?? (k => k);
        var distinct = agents.GroupBy(a => a.Agent, StringComparer.Ordinal).Select(g => g.First()).ToList();

        var missing = distinct.Where(a => a.Resolution.Refuses).ToList();
        if (missing.Count > 0)
        {
            var names = string.Join("; ", missing.Select(a => $"{title(a.Agent)} ({ProviderName(a.Resolution.Choice.Provider)})"));
            return new DomainError(
                EngineErrorCodes.ProviderNotConfigured,
                $"These agents use a provider the project has no usable connection for: {names}. Bind a connection or choose another model.")
            {
                Details = [.. missing.Select(a => $"{a.Agent}: {a.Resolution.Choice.Provider.ToWire()}")],
                LlmProblems = [.. missing.Select(a => new AgentLlmProblem(a.Agent, a.Resolution.Choice.Provider, a.Resolution.Choice.Model))],
            };
        }

        var retired = distinct
            .Where(a => ModelCatalogRules.RetirementOf(retiresOn(a.Resolution.Choice), today) == ModelRetirement.Retired)
            .ToList();
        if (retired.Count > 0)
        {
            var first = retired[0];
            return new DomainError(
                EngineErrorCodes.ModelUnavailable,
                retired.Count == 1
                    ? $"{first.Resolution.Choice.Model} isn't available. Choose another model for {title(first.Agent)}."
                    : $"These models aren't available: {string.Join("; ", retired.Select(a => $"{a.Resolution.Choice.Model} ({title(a.Agent)})"))}. Choose other models.")
            {
                Details = [.. retired.Select(a => $"{a.Agent}: {a.Resolution.Choice.Model}")],
                LlmProblems = [.. retired.Select(a => new AgentLlmProblem(a.Agent, a.Resolution.Choice.Provider, a.Resolution.Choice.Model))],
            };
        }

        return null;
    }

    /// <summary>
    /// FR-609: a pack agent's saved choice. A provider and model are the choice. A model saved before 1.1.0 (no provider) is
    /// matched to its provider by the model catalog (<paramref name="catalogProvider"/>); one the catalog doesn't know is
    /// kept, with a warning, and runs on the project's provider as before. Neither: the project default.
    /// </summary>
    public static SavedAgentLlm Saved(LlmProvider? provider, string? model, Func<string, LlmProvider?> catalogProvider)
    {
        ArgumentNullException.ThrowIfNull(catalogProvider);
        var trimmed = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        if (trimmed is null)
        {
            return new SavedAgentLlm(null, null, null);
        }

        if (provider is { } chosen)
        {
            return new SavedAgentLlm(new LlmChoice(chosen, trimmed), trimmed, null);
        }

        return catalogProvider(trimmed) is { } matched
            ? new SavedAgentLlm(new LlmChoice(matched, trimmed), trimmed, null)
            : new SavedAgentLlm(null, trimmed, $"The model '{trimmed}' isn't in the model catalog, so no provider could be matched. It runs on the project's provider; choose a provider and model.");
    }

    /// <summary>A provider's name for messages (<c>OpenAI</c>, <c>Gemini</c>).</summary>
    public static string ProviderName(LlmProvider provider) => provider switch
    {
        LlmProvider.Anthropic => "Anthropic",
        LlmProvider.Openai => "OpenAI",
        LlmProvider.Gemini => "Gemini",
        LlmProvider.Xai => "xAI",
        LlmProvider.Mistral => "Mistral",
        LlmProvider.Openrouter => "OpenRouter",
        LlmProvider.Ollama => "Ollama",
        LlmProvider.Fake => "Fake",
        _ => provider.ToWire(),
    };
}
