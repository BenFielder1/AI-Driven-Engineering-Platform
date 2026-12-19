import type { keyedProviders } from './connections-api'

type KeyedProvider = (typeof keyedProviders)[number]

/**
 * FR-78, FR-598: what each hosted provider's key looks like and where its owner creates one. Shown in "Add an LLM key"
 * under the key field; the link opens the provider's own key page in a new tab.
 */
export const llmKeyHelp: Record<KeyedProvider, { hint: string; where: string; url: string }> = {
  anthropic: { hint: 'An Anthropic API key starts with sk-ant-.', where: 'the Claude Console', url: 'https://console.anthropic.com/settings/keys' },
  openai: { hint: 'An OpenAI API key starts with sk-.', where: 'the OpenAI dashboard', url: 'https://platform.openai.com/api-keys' },
  gemini: {
    hint: 'A Gemini API key from Google AI Studio. It usually starts with AIza.',
    where: 'Google AI Studio',
    url: 'https://aistudio.google.com/apikey',
  },
  xai: { hint: 'An xAI API key for Grok starts with xai-.', where: 'the xAI Console', url: 'https://console.x.ai' },
  mistral: { hint: 'A Mistral API key from La Plateforme.', where: 'the Mistral console', url: 'https://console.mistral.ai/api-keys' },
  openrouter: {
    hint: 'An OpenRouter API key starts with sk-or-. Its models come from many providers; search them when you pick one.',
    where: 'OpenRouter',
    url: 'https://openrouter.ai/settings/keys',
  },
}
