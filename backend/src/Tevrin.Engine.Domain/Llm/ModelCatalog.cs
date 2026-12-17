using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Domain.Llm;

/// <summary>
/// FR-602, §4.133: the model catalog, the one place model limits, prices and retirement dates live. USD per million
/// tokens. Every value was re-checked at the provider's own pages on <see cref="CheckedOn"/>; each entry's
/// <see cref="CatalogModel.Source"/> names them. Values marked "derived" are computed from a rule the page states, not
/// listed. OpenRouter has no entries: its models and prices come from its models endpoint (FR-603).
/// The drift workflow (FR-603) reads <c>catalog-ids.json</c> beside this file, kept equal to <see cref="IdsByProvider"/>
/// by a test.
/// </summary>
public static class ModelCatalog
{
    /// <summary>FR-602: the day the values were checked at their sources.</summary>
    public static DateOnly CheckedOn { get; } = new(2026, 12, 17);

    private const string AnthropicSource =
        "https://platform.claude.com/docs/en/about-claude/pricing; https://platform.claude.com/docs/en/models/overview; https://platform.claude.com/docs/en/about-claude/model-deprecations";

    private const string OpenAiSource =
        "https://developers.openai.com/api/docs/pricing; https://developers.openai.com/api/docs/models/{id}; https://developers.openai.com/api/docs/deprecations";

    private const string GeminiSource =
        "https://aistudio.google.com/docs/pricing; https://aistudio.google.com/docs/models/{id}; https://aistudio.google.com/docs/caching; https://aistudio.google.com/docs/deprecations";

    private const string XaiSource =
        "https://docs.grok.com/docs/models/{id}; https://docs.grok.com/developers/grok-4-7; https://docs.grok.com/developers/advanced-api-usage/prompt-caching/usage-and-pricing";

    private const string MistralSource =
        "https://docs.mistral.ai/models/mistral-large-4-0; https://docs.mistral.ai/inference/pricing";

    private const string LocalSource = "Runs locally or offline: no charge.";

    /// <summary>Anthropic: prompts over 100,000 tokens (all input, cache reads and writes counted) pay the higher rate for
    /// the whole request (Haiku 5.5 only).</summary>
    private const long AnthropicLongPrompt = 100_001;

    /// <summary>OpenAI: requests above 272,000 input tokens (cached included) pay the long rates for all tokens: 2x input
    /// and cache, 1.5x output.</summary>
    private const long OpenAiLongPrompt = 272_001;

    /// <summary>xAI: a prompt that reaches 200,000 tokens pays the higher rate for all tokens.</summary>
    private const long XaiLongPrompt = 200_000;

    /// <summary>Gemini: "Starting January 12, 2027, cache writes on all Gemini 4 models cost 1.25x your service tier's base
    /// input rate". Before then implicit-cache writes have no surcharge.</summary>
    private static readonly DateOnly GeminiCacheWriteFrom = new(2027, 1, 12);

    /// <summary>Gemini 3.8 Flash's prices double on this day.</summary>
    private static readonly DateOnly GeminiFlashRiseFrom = new(2027, 1, 1);

    /// <summary>Every catalog model, by provider in <c>LlmProviderKeys.DisplayOrder</c>, newest first within a provider.
    /// Each <see cref="CatalogModel.Source"/> names that model's own pages (<c>{id}</c> filled in).</summary>
    public static IReadOnlyList<CatalogModel> All { get; } = WithSources(
    [
        // ---------------------------------------------------------------- Anthropic: max output 128K (Messages API).
        // Cache write: 5-minute (CacheWrite) and 1-hour (CacheWriteLong). RetiresOn: "not sooner than" dates.
        new(LlmProvider.Anthropic, "claude-opus-5-5", "Claude Opus 5.5", 1_000_000, 128_000,
            [new(null, 4m, 0.20m, 20m, CacheWrite: 5m, CacheWriteLong: 8m)], AnthropicSource,
            Recommended: true, RetiresOn: new(2027, 9, 22)),
        new(LlmProvider.Anthropic, "claude-fable-5-2", "Claude Fable 5.2", 1_000_000, 128_000,
            [new(null, 8m, 0.20m, 40m, CacheWrite: 10m, CacheWriteLong: 16m)], AnthropicSource,
            RetiresOn: new(2027, 11, 9)),
        new(LlmProvider.Anthropic, "claude-sonnet-5-5", "Claude Sonnet 5.5", 1_000_000, 128_000,
            [new(null, 2m, 0.10m, 10m, CacheWrite: 2.50m, CacheWriteLong: 4m)], AnthropicSource,
            RetiresOn: new(2027, 9, 28)),
        new(LlmProvider.Anthropic, "claude-haiku-5-5", "Claude Haiku 5.5", 1_000_000, 128_000,
            [new(null, 0.10m, 0.01m, 0.50m, CacheWrite: 0.125m, CacheWriteLong: 0.20m,
                LongPrompt: new(AnthropicLongPrompt, 0.50m, 2.50m, 0.05m, CacheWrite: 0.625m, CacheWriteLong: 1m))], AnthropicSource,
            RetiresOn: new(2027, 10, 7)),

        // Older Anthropic models: out of the picker, priced so projects that use them still run and show cost.
        new(LlmProvider.Anthropic, "claude-fable-5-1", "Claude Fable 5.1", 1_000_000, 128_000,
            [new(null, 10m, 0.25m, 50m, CacheWrite: 12.50m, CacheWriteLong: 20m)], AnthropicSource,
            InPicker: false, RetiresOn: new(2027, 9, 1)),
        new(LlmProvider.Anthropic, "claude-opus-5", "Claude Opus 5", 1_000_000, 128_000,
            [new(null, 5m, 0.50m, 25m, CacheWrite: 6.25m, CacheWriteLong: 10m)], AnthropicSource,
            InPicker: false, RetiresOn: new(2027, 7, 24)),
        new(LlmProvider.Anthropic, "claude-sonnet-5", "Claude Sonnet 5", 1_000_000, 128_000,
            [new(null, 2m, 0.20m, 10m, CacheWrite: 2.50m, CacheWriteLong: 4m)], AnthropicSource,
            InPicker: false, RetiresOn: new(2027, 6, 30)),

        // claude-haiku-4-5: 200K context, 64K output; its "not sooner than 2026-10-15" date passed with no deprecation.
        new(LlmProvider.Anthropic, "claude-haiku-4-5", "Claude Haiku 4.5", 200_000, 64_000,
            [new(null, 1m, 0.10m, 5m, CacheWrite: 1.25m, CacheWriteLong: 2m)], AnthropicSource,
            InPicker: false),

        // ---------------------------------------------------------------- OpenAI: context 1,050,000, max input 922,000,
        // max output 128,000. CacheWrite: the 30-minute write, billed at 1.25x input instead of the input rate. Long-tier
        // writes (derived: 30-minute writes are 1.25x input, so 1.25x the tier's input; gpt-6.3-astra's 20 is listed). No
        // retirement announced.
        new(LlmProvider.Openai, "gpt-6.3-astra", "GPT-6.3 Astra", 1_050_000, 128_000,
            [new(null, 8m, 0.40m, 40m, CacheWrite: 10m, LongPrompt: new(OpenAiLongPrompt, 16m, 60m, 0.80m, CacheWrite: 20m))],
            OpenAiSource, MaxInputTokens: 922_000),
        new(LlmProvider.Openai, "gpt-6.2-sol", "GPT-6.2 Sol", 1_050_000, 128_000,
            [new(null, 2m, 0.10m, 10m, CacheWrite: 2.50m, LongPrompt: new(OpenAiLongPrompt, 4m, 15m, 0.20m, CacheWrite: 5m))],
            OpenAiSource, Recommended: true, MaxInputTokens: 922_000),
        new(LlmProvider.Openai, "gpt-6.1-terra", "GPT-6.1 Terra", 1_050_000, 128_000,
            [new(null, 1m, 0.05m, 5m, CacheWrite: 1.25m, LongPrompt: new(OpenAiLongPrompt, 2m, 7.50m, 0.10m, CacheWrite: 2.50m))],
            OpenAiSource, MaxInputTokens: 922_000),
        new(LlmProvider.Openai, "gpt-6-luna", "GPT-6 Luna", 1_050_000, 128_000,
            [new(null, 0.10m, 0.01m, 0.50m, CacheWrite: 0.125m, LongPrompt: new(OpenAiLongPrompt, 0.20m, 0.75m, 0.02m, CacheWrite: 0.25m))],
            OpenAiSource, MaxInputTokens: 922_000),

        // Older OpenAI models. gpt-6-astra's page states no cache-write price: unknown, never 0.
        new(LlmProvider.Openai, "gpt-6-astra", "GPT-6 Astra", 1_050_000, 128_000,
            [new(null, 10m, 1m, 50m, CacheWriteUnknown: true, LongPrompt: new(OpenAiLongPrompt, 20m, 75m, 2m))],
            OpenAiSource, InPicker: false, MaxInputTokens: 922_000),
        new(LlmProvider.Openai, "gpt-6.1-sol", "GPT-6.1 Sol", 1_050_000, 128_000,
            [new(null, 2m, 0.10m, 10m, CacheWrite: 2.50m, LongPrompt: new(OpenAiLongPrompt, 4m, 15m, 0.20m, CacheWrite: 5m))],
            OpenAiSource, InPicker: false, MaxInputTokens: 922_000),

        // ---------------------------------------------------------------- Gemini: 1,048,576 context; maximum output from
        // the models endpoint (§4.133: 65,536 by default, more with long decode). Implicit caching only (4,096-token minimum, no storage fee); writes 1.25x input from 2027-01-12
        // (derived: 5 / 3.75 / 1.875). No long-prompt tier, no shutdown date.
        new(LlmProvider.Gemini, "gemini-4-carbon", "Gemini 4 Carbon", 1_048_576, null,
            [new(null, 4m, 0.20m, 20m), new(GeminiCacheWriteFrom, 4m, 0.20m, 20m, CacheWrite: 5m)], GeminiSource,
            Recommended: true),
        new(LlmProvider.Gemini, "gemini-4-neon", "Gemini 4 Neon", 1_048_576, null,
            [new(null, 3m, 0.15m, 15m), new(GeminiCacheWriteFrom, 3m, 0.15m, 15m, CacheWrite: 3.75m)], GeminiSource),
        new(LlmProvider.Gemini, "gemini-4-hydrogen", "Gemini 4 Hydrogen", 1_048_576, null,
            [new(null, 1.50m, 0.075m, 7.50m), new(GeminiCacheWriteFrom, 1.50m, 0.075m, 7.50m, CacheWrite: 1.875m)], GeminiSource),
        new(LlmProvider.Gemini, "gemini-3.8-flash", "Gemini 3.8 Flash", 1_048_576, null,
            [new(null, 0.75m, 0.075m, 3.75m), new(GeminiFlashRiseFrom, 1.50m, 0.15m, 7.50m)], GeminiSource),

        // ---------------------------------------------------------------- xAI: no cache-write charge; no stated output
        // limit (grok-4.7: "No text output limit"; grok-4.3: not stated), so the models endpoint or the fallback applies.
        new(LlmProvider.Xai, "grok-4.7", "Grok 4.7", 500_000, null,
            [new(null, 2m, 0.50m, 6m, LongPrompt: new(XaiLongPrompt, 4m, 12m, 1m))], XaiSource, Recommended: true),
        new(LlmProvider.Xai, "grok-4.3", "Grok 4.3", 1_000_000, null,
            [new(null, 1.25m, 0.20m, 2.50m, LongPrompt: new(XaiLongPrompt, 2.50m, 5m, 0.40m))], XaiSource),

        // ---------------------------------------------------------------- Mistral: max output not stated.
        new(LlmProvider.Mistral, "mistral-large-4-0", "Mistral Large 4", 1_000_000, null,
            [new(null, 0.70m, 0.07m, 2.10m)], MistralSource, Recommended: true),

        // ---------------------------------------------------------------- Keyless: free.
        new(LlmProvider.Ollama, "qwen2.5-coder", "Qwen2.5 Coder", 32_768, 16_000, [new(null, 0m, 0m, 0m)], LocalSource),
        new(LlmProvider.Fake, "fake-1", "Fake (offline)", 1_000_000, 128_000, [new(null, 0m, 0m, 0m)], LocalSource),
    ]);

    private static IReadOnlyList<CatalogModel> WithSources(CatalogModel[] models) =>
        [.. models.Select(m => m with { Source = m.Source.Replace("{id}", m.Id, StringComparison.Ordinal) })];

    /// <summary>The provider's catalog models, in catalog order.</summary>
    public static IReadOnlyList<CatalogModel> For(LlmProvider provider) => [.. All.Where(m => m.Provider == provider)];

    /// <summary>The catalog entry of <paramref name="model"/> for <paramref name="provider"/> (trimmed, case-insensitive).</summary>
    public static CatalogModel? Find(LlmProvider provider, string? model) =>
        Find(model) is { } found && found.Provider == provider ? found : null;

    /// <summary>The catalog entry with that id, whatever the provider (ids are unique across the catalog).</summary>
    public static CatalogModel? Find(string? model)
    {
        var id = model?.Trim();
        return string.IsNullOrEmpty(id) ? null : All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>FR-603: the catalog ids per provider wire value, for the weekly drift workflow (<c>catalog-ids.json</c>).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> IdsByProvider() =>
        Agents.LlmProviderKeys.DisplayOrder
            .Where(p => Agents.LlmProviderKeys.Required(p))
            .ToDictionary(p => Common.EnumStrings.ToWire(p), p => (IReadOnlyList<string>)[.. For(p).Select(m => m.Id)]);
}
