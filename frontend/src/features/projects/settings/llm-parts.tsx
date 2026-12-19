import type { Schemas } from '../../../api/client'
import { Alert } from '../../../components/ui/alert'
import { bindingSummary } from '../../connections/connection-format'
import { CredentialStatusBadge } from '../../connections/credential-status-badge'
import { agentLabel } from '../agent-llm-choice'
import { llmProviderLabels } from '../llm-provider-labels'
import { fromCatalog } from '../model-options'
import { ModelRetirementBadge } from '../model-picker'
import type { LlmSettings } from '../projects-api'
import { isKeyed } from './llm-form-model'

type LlmProvider = Schemas['LlmProvider']
type Binding = Schemas['LlmBindingDto']

/** The bound connection as every member sees it: "Anthropic · connected by Ana (••••a1b2)", its label and status. */
export function BindingSummary({ binding, testId = 'llm-binding' }: { binding: Binding; testId?: string }) {
  return (
    <div className="flex flex-col gap-1 text-sm" data-testid={testId}>
      <span className="flex flex-wrap items-center gap-2">
        <span className="font-medium">{bindingSummary(binding)}</span>
        <CredentialStatusBadge status={binding.status} />
      </span>
      <span className="text-muted-foreground">Connection “{binding.label}”</span>
    </div>
  )
}

/** Warnings about the key runs would use for `provider` (FR-79): an invalid bound key, or none at all. */
export function KeyWarning({ llm, provider, binding }: { llm: LlmSettings; provider: LlmProvider; binding: Binding | null }) {
  if (!isKeyed(provider)) {
    return null
  }
  const name = llmProviderLabels[provider]
  if (binding?.provider === provider) {
    return binding.status === 'invalid' ? (
      <Alert tone="warning" title="The bound key is invalid">
        <p>
          {name} rejected the bound connection&apos;s key, so runs fail. Its owner can add a new key under Connections and an
          Owner can bind it here.
        </p>
      </Alert>
    ) : null
  }
  const systemKey = llm.providers.find((p) => p.provider === provider)?.configured === true
  return systemKey ? (
    <Alert tone="info">
      <p>No connection is bound, so runs use the server&apos;s {name} system key.</p>
    </Alert>
  ) : (
    <Alert tone="warning" title="No LLM key for this project">
      <p>
        No {name} connection is bound, so starting a run is refused and nothing runs, unless an admin allows system keys.
        A project Owner can bind one of their own connections here.
      </p>
    </Alert>
  )
}

/** FR-603: a model id with its "Retires {date}" or "Retired" flag from the provider's catalog. */
export function ModelWithFlag({ id, catalog }: { id: string; catalog: readonly Schemas['LlmModelDto'][] }) {
  const m = catalog.find((c) => c.id === id)
  return (
    <span className="flex flex-wrap items-center gap-2">
      <span className="font-mono">{id}</span>
      <ModelRetirementBadge model={m ? fromCatalog(m) : undefined} />
    </span>
  )
}

/** "Used by Code review and Plan generator." for a provider's connection (FR-607, FR-608). */
export function usedByText(agents: readonly string[]): string | null {
  if (agents.length === 0) {
    return null
  }
  const names = agents.map(agentLabel)
  const list = names.length === 1 ? names[0] : `${names.slice(0, -1).join(', ')} and ${names.at(-1) ?? ''}`
  return `Used by ${list ?? ''}.`
}
