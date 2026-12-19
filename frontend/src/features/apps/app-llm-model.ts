import type { Schemas } from '../../api/client'
import { connectionLabel } from '../connections/connection-format'
import { keyedProviders } from '../connections/connections-api'
import { llmProviderLabels } from '../projects/labels'
import type { AppLlmBinding } from './llm-api'

type LlmProvider = Schemas['LlmProvider']

/** FR-497, FR-598: the hosted providers need one of the owner's connections; Ollama and Fake take none. */
export const needsConnection = (p: LlmProvider | ''): p is LlmProvider => keyedProviders.some((k) => k === p)

/** FR-497 (SPEC acceptance): the overview's note for an app with no binding. */
export const NO_LLM_NOTE = 'No LLM set: runs are refused with PROVIDER_NOT_CONFIGURED'

/** Whether the app has a binding at all (a provider and a model). */
export const hasBinding = (b: AppLlmBinding): b is AppLlmBinding & { provider: LlmProvider; model: string } =>
  b.provider !== null && b.model !== null && b.model.trim() !== ''

/** FR-497: "Runs use Anthropic/claude-opus-5-5 with Work key (••••a1b2)", or the no-binding note. */
export function bindingStatus(b: AppLlmBinding): string {
  if (!hasBinding(b)) {
    return NO_LLM_NOTE
  }
  const target = `${llmProviderLabels[b.provider]}/${b.model}`
  if (!needsConnection(b.provider)) {
    return `Runs use ${target} (no key needed)`
  }
  return b.credentialLabel !== null && b.credentialLast4 !== null
    ? `Runs use ${target} with ${connectionLabel({ label: b.credentialLabel, last4: b.credentialLast4 })}`
    : `Runs use ${target}`
}

/**
 * FR-497, §4.115: why a set binding can't run the app's runs (`usable: false`), or null. A missing binding is the
 * no-binding note instead. A keyed binding is unusable when its connection was deleted or isn't for that provider.
 */
export function unusableReason(b: AppLlmBinding): string | null {
  if (b.usable || !hasBinding(b)) {
    return null
  }
  return needsConnection(b.provider)
    ? `Its ${llmProviderLabels[b.provider]} connection is missing or can't be used, so runs are refused with PROVIDER_NOT_CONFIGURED. Choose one of your connections.`
    : 'Runs are refused with PROVIDER_NOT_CONFIGURED until you save a provider and model again.'
}
