import type { Schemas } from '../../api/client'

type LlmProvider = Schemas['LlmProvider']
type LlmModel = Schemas['LlmModelDto']
type ConnectionModel = Schemas['LlmConnectionModelDto']
type Price = Schemas['LlmModelPriceDto']

/**
 * 1.1.0 M124 (FR-602, §4.133): the model catalog as the backend's `ModelCatalog` holds it, for the MSW handlers. Older
 * entries are `inPicker: false`. Retirement dates are the providers' "not sooner than" dates; none is within 30 days of
 * the mocks' today, so tests set `retiringSoon`/`retired` on the models they need.
 */
interface Entry {
  id: string
  name: string
  context: number
  maxOutput: number | null
  recommended?: boolean
  inPicker?: boolean
  retiresOn?: string
  /** input, cached, output (USD per million); `null`: cost unknown. */
  price: [number, number, number, (number | null)?] | null
}

const catalog: Record<LlmProvider, Entry[]> = {
  anthropic: [
    { id: 'claude-opus-5-5', name: 'Claude Opus 5.5', context: 1_000_000, maxOutput: 128_000, recommended: true, retiresOn: '2027-09-22', price: [4, 0.2, 20, 5] },
    { id: 'claude-fable-5-2', name: 'Claude Fable 5.2', context: 1_000_000, maxOutput: 128_000, retiresOn: '2027-11-09', price: [8, 0.2, 40, 10] },
    { id: 'claude-sonnet-5-5', name: 'Claude Sonnet 5.5', context: 1_000_000, maxOutput: 128_000, retiresOn: '2027-09-28', price: [2, 0.1, 10, 2.5] },
    { id: 'claude-haiku-5-5', name: 'Claude Haiku 5.5', context: 1_000_000, maxOutput: 128_000, retiresOn: '2027-10-07', price: [0.1, 0.01, 0.5, 0.125] },
    { id: 'claude-haiku-4-5', name: 'Claude Haiku 4.5', context: 200_000, maxOutput: 64_000, inPicker: false, price: [1, 0.1, 5, 1.25] },
  ],
  openai: [
    { id: 'gpt-6.3-astra', name: 'GPT-6.3 Astra', context: 1_050_000, maxOutput: 128_000, price: [8, 0.4, 40, 10] },
    { id: 'gpt-6.2-sol', name: 'GPT-6.2 Sol', context: 1_050_000, maxOutput: 128_000, recommended: true, price: [2, 0.1, 10, 2.5] },
    { id: 'gpt-6-astra', name: 'GPT-6 Astra', context: 1_050_000, maxOutput: 128_000, inPicker: false, price: [10, 1, 50] },
    { id: 'gpt-6.1-sol', name: 'GPT-6.1 Sol', context: 1_050_000, maxOutput: 128_000, inPicker: false, price: [2, 0.1, 10, 2.5] },
  ],
  gemini: [
    { id: 'gemini-4-carbon', name: 'Gemini 4 Carbon', context: 1_048_576, maxOutput: null, recommended: true, price: [4, 0.2, 20] },
    { id: 'gemini-3.8-flash', name: 'Gemini 3.8 Flash', context: 1_048_576, maxOutput: null, price: [0.75, 0.075, 3.75] },
  ],
  xai: [
    { id: 'grok-4.7', name: 'Grok 4.7', context: 500_000, maxOutput: null, recommended: true, price: [2, 0.5, 6] },
    { id: 'grok-4.3', name: 'Grok 4.3', context: 1_000_000, maxOutput: null, price: [1.25, 0.2, 2.5] },
  ],
  mistral: [{ id: 'mistral-large-4-0', name: 'Mistral Large 4', context: 1_000_000, maxOutput: null, recommended: true, price: [0.7, 0.07, 2.1] }],
  openrouter: [],
  ollama: [{ id: 'qwen2.5-coder', name: 'Qwen2.5 Coder', context: 32_768, maxOutput: 16_000, price: [0, 0, 0] }],
  fake: [{ id: 'fake-1', name: 'Fake (offline)', context: 1_000_000, maxOutput: 128_000, price: [0, 0, 0] }],
}

/** Server default models (`Llm:Providers:<P>:DefaultModel`; the new providers have none in appsettings yet). */
export const defaultModels: Record<LlmProvider, string> = {
  anthropic: 'claude-opus-5-5',
  openai: 'gpt-6-astra',
  gemini: 'gemini-4-carbon',
  xai: 'grok-4.7',
  mistral: 'mistral-large-4-0',
  openrouter: '',
  ollama: 'qwen2.5-coder',
  fake: 'fake-1',
}

const flags = (e: Pick<Entry, 'retiresOn'>) => ({ retiresOn: e.retiresOn ?? null, retiringSoon: false, retired: false })

/** `GET /api/llm/providers` catalogs (`LlmModelDto`; "not stated" output limits use `Llm:MaxOutputTokens`, 16,000). */
export const defaultCatalogs = (): Record<LlmProvider, LlmModel[]> =>
  Object.fromEntries(
    Object.entries(catalog).map(([provider, entries]) => [
      provider,
      entries.map((e) => ({
        id: e.id,
        name: e.name,
        maxOutputTokens: e.maxOutput ?? 16_000,
        contextTokens: e.context,
        recommended: e.recommended ?? false,
        inPicker: e.inPicker ?? true,
        ...flags(e),
      })),
    ]),
  ) as Record<LlmProvider, LlmModel[]>

const price = (p: Entry['price']): Price | null =>
  p === null
    ? null
    : { input: p[0], cachedInput: p[1], output: p[2], cacheWrite: p[3] ?? null, cacheWriteUnknown: false, longPrompt: null, changesOn: null }

/** A model the provider lists that isn't in the catalog: no name, limits or price ("cost unknown"). */
export const uncataloguedModel = (id: string, overrides: Partial<ConnectionModel> = {}): ConnectionModel => ({
  id,
  name: id,
  inCatalog: false,
  recommended: false,
  inPicker: false,
  contextTokens: null,
  maxOutputTokens: null,
  price: null,
  retiresOn: null,
  retiringSoon: false,
  retired: false,
  ...overrides,
})

/** An OpenRouter list: no catalog, many labs (GLM among them), prices from its API. */
const openRouterModels = (): ConnectionModel[] => [
  uncataloguedModel('anthropic/claude-opus-5-5', { name: 'Anthropic: Claude Opus 5.5', contextTokens: 1_000_000, price: price([4, 0.2, 20]) }),
  uncataloguedModel('google/gemini-4-carbon', { name: 'Google: Gemini 4 Carbon', contextTokens: 1_048_576, price: price([4, 0.2, 20]) }),
  uncataloguedModel('mistralai/mistral-large-4-0', { name: 'Mistral: Mistral Large 4', contextTokens: 1_000_000, price: price([0.7, 0.07, 2.1]) }),
  uncataloguedModel('openai/gpt-6.2-sol', { name: 'OpenAI: GPT-6.2 Sol', contextTokens: 1_050_000, price: price([2, 0.1, 10]) }),
  uncataloguedModel('z-ai/glm-5.1', { name: 'Z.AI: GLM 5.1', contextTokens: 200_000, price: price([0.6, 0.11, 2.2]) }),
  uncataloguedModel('z-ai/glm-5.1-air', { name: 'Z.AI: GLM 5.1 Air', contextTokens: 128_000, price: null }),
]

/**
 * `GET /api/me/connections/llm/{id}/models` for a provider: the catalog models (with prices) first, then the others the
 * key can use by id. Older catalog models are listed too (`inPicker: false`), as the API does.
 */
export function connectionModelsFor(provider: LlmProvider): ConnectionModel[] {
  if (provider === 'openrouter') {
    return openRouterModels()
  }
  const listed = catalog[provider].map(
    (e): ConnectionModel => ({
      id: e.id,
      name: e.name,
      inCatalog: true,
      recommended: e.recommended ?? false,
      inPicker: e.inPicker ?? true,
      contextTokens: e.context,
      maxOutputTokens: e.maxOutput,
      price: price(e.price),
      ...flags(e),
    }),
  )
  return provider === 'openai' ? [...listed, uncataloguedModel('gpt-6.2-sol-preview')] : listed
}
