using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>Picks the provider, model and credential for an agent run (FR-22, FR-79, D-V2-5).</summary>
public interface ILlmResolver
{
    /// <summary>
    /// The project's LLM settings (provider, the agent's model or the default model) when saved, else the system
    /// defaults (<c>ILlmProviderCatalog.FallbackProvider</c>, with its configured models); plus the key.
    /// </summary>
    Task<ResolvedLlm> ResolveAsync(Guid projectId, string agent, CancellationToken cancellationToken);

    /// <summary>
    /// §4.132 (1.1.0): as <see cref="ResolveAsync(Guid, string, CancellationToken)"/> for an engine agent whose definition
    /// carries a choice of its own (<see cref="Tevrin.Engine.Domain.Pipelines.AgentStageDefinition.Provider"/> and model):
    /// an own pack's agent runs on it (rule 2, with the project's connection for that provider), an installed pack's or app
    /// run's only when the binding can honour it (rule 3), else on the default. The default implementation ignores the
    /// choice (hosts without per-agent providers).
    /// </summary>
    Task<ResolvedLlm> ResolveAsync(Guid projectId, string agent, Tevrin.Engine.Domain.Agents.LlmChoice? agentChoice, CancellationToken cancellationToken) =>
        ResolveAsync(projectId, agent, cancellationToken);

    /// <summary>
    /// The key for <paramref name="provider"/> (<c>LlmConnectionRules.ChooseKey</c>): the project's bound connection
    /// (FR-79) whoever triggered the run; else the system key, only with <c>Llm:AllowSystemKeys=true</c>; none for
    /// Ollama/Fake or when nothing is usable. A bound key that can't be decrypted is no key (never a silent fallback).
    /// </summary>
    Task<LlmKey> KeyAsync(Guid projectId, LlmProvider provider, CancellationToken cancellationToken);

    /// <summary>The <see cref="ILlmProvider"/> implementation of a provider.</summary>
    ILlmProvider ProviderFor(LlmProvider provider);
}
