using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>FR-78, FR-598: <see cref="ILlmKeyValidator"/> over the registered hosted providers (their typed HttpClients).</summary>
public sealed class LlmKeyValidator(IEnumerable<ILlmProvider> providers) : ILlmKeyValidator
{
    public Task<LlmKeyCheck> CheckAsync(LlmProvider provider, string apiKey, CancellationToken cancellationToken) =>
        Hosted(providers, provider).CheckKeyAsync(apiKey, cancellationToken);

    /// <summary>The last registered hosted provider of that kind (tests register replacements later).</summary>
    public static IHostedLlmProvider Hosted(IEnumerable<ILlmProvider> providers, LlmProvider provider) =>
        providers.OfType<IHostedLlmProvider>().LastOrDefault(p => p.Kind == provider)
        ?? throw new ArgumentOutOfRangeException(nameof(provider), provider, "Only the hosted providers have keys.");
}

/// <summary>
/// FR-603: the models a hosted provider's key can use, from the provider's models endpoint. Lists models only; it never
/// requests a completion (CLAUDE.md rule 10: completions run through the engine runner).
/// </summary>
public interface ILlmModelLister
{
    /// <summary>Failures throw <see cref="LlmProviderException"/>; a rejected key has status 401 or 403.</summary>
    Task<IReadOnlyList<ProviderListedModel>> ListAsync(LlmProvider provider, string apiKey, CancellationToken cancellationToken);
}

/// <summary>FR-603: <see cref="ILlmModelLister"/> over the registered hosted providers.</summary>
public sealed class LlmModelLister(IEnumerable<ILlmProvider> providers) : ILlmModelLister
{
    public Task<IReadOnlyList<ProviderListedModel>> ListAsync(LlmProvider provider, string apiKey, CancellationToken cancellationToken) =>
        LlmKeyValidator.Hosted(providers, provider).ListModelsAsync(apiKey, cancellationToken);
}
