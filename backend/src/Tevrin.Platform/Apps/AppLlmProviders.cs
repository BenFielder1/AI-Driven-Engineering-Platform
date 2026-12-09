using Microsoft.Extensions.Configuration;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Platform.Apps;

/// <summary>
/// FR-157, FR-497 (1.0.0, M103): whether this deployment turned an LLM provider on, read from the same keys as the API's
/// catalog (<c>Llm:Providers:{Anthropic|OpenAI|Ollama|Fake}:Enabled</c>, default <c>true</c>, <see cref="LlmProviderOptions"/>),
/// so the consumer host, which has no LLM catalog, refuses an app whose bound provider was turned off. Reads configuration
/// directly rather than binding <see cref="LlmOptions"/> a second time in the API.
/// </summary>
public sealed class AppLlmProviders(IConfiguration configuration)
{
    public bool IsEnabled(LlmProvider provider) =>
        configuration.GetValue<bool?>($"{LlmOptions.SectionName}:Providers:{SectionOf(provider)}:Enabled") ?? true;

    private static string SectionOf(LlmProvider provider) => provider switch
    {
        LlmProvider.Anthropic => nameof(LlmProvidersOptions.Anthropic),
        LlmProvider.Openai => nameof(LlmProvidersOptions.OpenAI),
        LlmProvider.Ollama => nameof(LlmProvidersOptions.Ollama),
        LlmProvider.Fake => nameof(LlmProvidersOptions.Fake),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };
}
