import type { Schemas } from '../../api/client'

type LlmProvider = Schemas['LlmProvider']

/**
 * FR-598: every LLM provider, in the server's display order (`LlmProviderKeys.DisplayOrder`): the six hosted ones, then
 * Ollama and Fake (where enabled). For Zod enums and filters; the lists the API returns keep their own order.
 */
export const llmProviderValues = ['anthropic', 'openai', 'gemini', 'xai', 'mistral', 'openrouter', 'ollama', 'fake'] as const satisfies
  readonly LlmProvider[]

/** Compile-time check that `llmProviderValues` names every provider of the contract. */
export const llmProviderValuesComplete: Exclude<LlmProvider, (typeof llmProviderValues)[number]> extends never ? true : never = true

/** The providers that take a user key (FR-78, FR-598); Ollama and Fake are keyless. */
export const keyedProviders = ['anthropic', 'openai', 'gemini', 'xai', 'mistral', 'openrouter'] as const satisfies readonly LlmProvider[]

export const llmProviderLabels: Record<LlmProvider, string> = {
  anthropic: 'Anthropic',
  openai: 'OpenAI',
  gemini: 'Gemini',
  xai: 'Grok (xAI)',
  mistral: 'Mistral',
  openrouter: 'OpenRouter',
  ollama: 'Ollama',
  fake: 'Fake (testing)',
}
