import type { LlmConnectionModel, LlmModel, LlmModelPrice } from '../connections/connections-api'

/**
 * FR-602, FR-603: one model as the model picker shows it, from either source: a provider's catalog
 * (`GET /api/llm/providers`, no prices) or the models a connection's key can use
 * (`GET /api/me/connections/llm/{id}/models`). `price` is `undefined` when the source doesn't give one (nothing is
 * shown) and `null` when the price is unknown ("cost unknown", never 0).
 */
export interface PickerModel {
  id: string
  name: string
  recommended: boolean
  inCatalog: boolean
  /** False for older catalog models: not offered, but shown when already chosen. */
  inPicker: boolean
  contextTokens: number | null
  maxOutputTokens: number | null
  price?: LlmModelPrice | null
  /** `YYYY-MM-DD`. */
  retiresOn: string | null
  retiringSoon: boolean
  retired: boolean
  /** The provider's name, when one picker lists several providers (the pack builder). */
  group?: string
}

/** A catalog model (`LlmModelDto`). Every catalog model is `inCatalog`. */
export const fromCatalog = (m: LlmModel, group?: string): PickerModel => ({
  id: m.id,
  name: m.name,
  recommended: m.recommended,
  inCatalog: true,
  inPicker: m.inPicker,
  contextTokens: m.contextTokens,
  maxOutputTokens: m.maxOutputTokens,
  retiresOn: m.retiresOn,
  retiringSoon: m.retiringSoon,
  retired: m.retired,
  ...(group === undefined ? {} : { group }),
})

/** A model from a connection's list (`LlmConnectionModelDto`). */
export const fromConnection = (m: LlmConnectionModel): PickerModel => ({
  id: m.id,
  name: m.name,
  recommended: m.recommended,
  inCatalog: m.inCatalog,
  inPicker: m.inPicker,
  contextTokens: m.contextTokens,
  maxOutputTokens: m.maxOutputTokens,
  price: m.price,
  retiresOn: m.retiresOn,
  retiringSoon: m.retiringSoon,
  retired: m.retired,
})

/** FR-603: catalog models first, in the order given (the server's), then the others by id. */
export function orderModels(models: readonly PickerModel[]): PickerModel[] {
  const catalog = models.filter((m) => m.inCatalog)
  const others = models.filter((m) => !m.inCatalog).sort((a, b) => a.id.localeCompare(b.id))
  return [...catalog, ...others]
}

/**
 * FR-602: the older catalog models (`inPicker` false) aren't offered; the one already chosen (`value`) always is, so it
 * stays visible with its flags. Models the provider lists that aren't in the catalog are offered.
 */
export const offeredModels = (models: readonly PickerModel[], value: string): PickerModel[] =>
  models.filter((m) => !m.inCatalog || m.inPicker || m.id === value.trim())

/** FR-603: case-insensitive search on id, name and provider; an empty query keeps every model. */
export function filterModels(models: readonly PickerModel[], query: string): PickerModel[] {
  const q = query.trim().toLowerCase()
  if (q === '') {
    return [...models]
  }
  return models.filter((m) => [m.id, m.name, m.group ?? ''].some((text) => text.toLowerCase().includes(q)))
}

const priceFormat = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD', minimumFractionDigits: 2, maximumFractionDigits: 4 })

/** "$4.00" (USD per million tokens). */
export const formatModelPrice = (usd: number) => priceFormat.format(usd)

/**
 * FR-602: "$4.00 in · $0.20 cached · $20.00 out per million tokens", or "Cost unknown" when the price is `null`
 * (never $0). `undefined` (the catalog list, which carries no prices) gives `null`: nothing to show.
 */
export function priceText(price: LlmModelPrice | null | undefined): string | null {
  if (price === undefined) {
    return null
  }
  if (price === null) {
    return 'Cost unknown'
  }
  return `${formatModelPrice(price.input)} in · ${formatModelPrice(price.cachedInput)} cached · ${formatModelPrice(price.output)} out per million tokens`
}

const compact = new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 2 })

/** "1M context", "922K context"; `null` when not stated. */
export const contextText = (tokens: number | null) => (tokens === null ? null : `${compact.format(tokens)} context`)

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeZone: 'UTC' })

/** A `YYYY-MM-DD` date in the viewer's locale, without a time-zone shift ("Jan 6, 2027"). */
export const formatModelDate = (date: string) => dateFormat.format(new Date(`${date}T00:00:00Z`))

/**
 * FR-603: the retirement flag of a model: "Retired" once its date has passed, "Retires {date}" within 30 days of it,
 * else `null`. Tevrin never switches the model itself; the flag tells the user to.
 */
export function retirementText(m: Pick<PickerModel, 'retired' | 'retiringSoon' | 'retiresOn'>): string | null {
  if (m.retired) {
    return 'Retired'
  }
  if (m.retiringSoon && m.retiresOn !== null) {
    return `Retires ${formatModelDate(m.retiresOn)}`
  }
  return null
}

/** The details line of a model: provider (when grouped), context and price. */
export const modelDetails = (m: PickerModel) =>
  [m.group ?? null, contextText(m.contextTokens), priceText(m.price)].filter((part) => part !== null).join(' · ')

/**
 * An option's accessible name: "Claude Opus 5.5 (recommended), Retires Jan 6, 2027, claude-opus-5-5, 1M context ·
 * $4.00 in · …". Name first, so typing a name's start finds it.
 */
export const modelOptionName = (m: PickerModel) =>
  [
    `${m.name}${m.recommended ? ' (recommended)' : ''}`,
    retirementText(m),
    m.name === m.id ? null : m.id,
    modelDetails(m) || null,
  ]
    .filter((part) => part !== null)
    .join(', ')
