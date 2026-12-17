using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Domain.Agents;

/// <summary>FR-22, FR-79, FR-598: which LLM providers need an API key, and the order providers are listed in.</summary>
public static class LlmProviderKeys
{
    /// <summary>FR-598: the hosted providers (Anthropic, OpenAI, Gemini, xAI, Mistral, OpenRouter) need a key; Ollama and
    /// Fake don't.</summary>
    public static bool Required(LlmProvider provider) => provider is not (LlmProvider.Ollama or LlmProvider.Fake);

    /// <summary>FR-598: the order providers are listed and looked through in: the hosted ones, then Ollama and Fake.</summary>
    public static IReadOnlyList<LlmProvider> DisplayOrder { get; } =
    [
        LlmProvider.Anthropic,
        LlmProvider.Openai,
        LlmProvider.Gemini,
        LlmProvider.Xai,
        LlmProvider.Mistral,
        LlmProvider.Openrouter,
        LlmProvider.Ollama,
        LlmProvider.Fake,
    ];
}
