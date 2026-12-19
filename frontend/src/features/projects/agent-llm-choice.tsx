import type { Ref } from 'react'

import type { Schemas } from '../../api/client'
import { SelectField } from '../../components/ui/select-field'
import { agentKeyLabel } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import type { LlmProviderOption } from '../connections/connections-api'
import { llmProviderLabels } from './llm-provider-labels'
import { ModelPicker } from './model-picker'

type LlmProvider = Schemas['LlmProvider']

/** FR-607: one agent's choice: '' = Use project default, else a provider and a model of that provider. */
export interface AgentLlmValue {
  provider: LlmProvider | ''
  model: string
}

export const USE_PROJECT_DEFAULT = 'Use project default'

/** Notes shown under some Build agents' choice (§4.132 rule 1). */
const agentNotes: Record<string, string> = {
  code_review: 'Build fix uses the same choice.',
}

/** A Build agent's name from its key (`code_review` → "Code review"). */
export const agentLabel = (key: string) => agentKeyLabel(key)

/**
 * FR-607: the providers an agent may be set to: those the caller can use (a valid key of their own, an allowed system
 * key, or no key needed), plus the agent's current provider so a choice made by another Owner stays shown.
 */
export function offeredAgentProviders(options: readonly LlmProviderOption[], current: LlmProvider | ''): LlmProviderOption[] {
  return options.filter((p) => p.usable || p.provider === current)
}

/** The model an agent starts with on `option`: its recommended catalog model, else its system default model. */
export const startModel = (option: LlmProviderOption) => option.catalog.find((m) => m.recommended)?.id ?? option.defaultModel

/** Whether some enabled provider still needs a key from the caller (the "Add a key" link shows then). */
export const someProviderNeedsKey = (options: readonly LlmProviderOption[]) => options.some((p) => !p.usable)

/**
 * FR-607: an agent's LLM: a provider select ("Use project default" first, then the providers offered) and, once a
 * provider is chosen, the catalog model picker for it (the models the caller's key lists when there is one).
 */
export function AgentLlmChoice({
  idPrefix,
  agent,
  value,
  onChange,
  options,
  connectionIdFor,
  errors,
  providerRef,
}: {
  /** The field ids: `${idPrefix}-provider` and `${idPrefix}-model` (error-summary targets). */
  idPrefix: string
  /** The agent key (`code_review`). */
  agent: string
  value: AgentLlmValue
  onChange: (value: AgentLlmValue) => void
  options: readonly LlmProviderOption[]
  /** The connection whose key lists the models for `provider`, or `null` (the provider's catalog). */
  connectionIdFor: (provider: LlmProvider) => string | null
  errors?: { provider?: string | undefined; model?: string | undefined } | undefined
  providerRef?: Ref<HTMLSelectElement>
}) {
  const label = agentLabel(agent)
  const offered = offeredAgentProviders(options, value.provider)
  const chosen = options.find((p) => p.provider === value.provider)
  const note = agentNotes[agent]
  return (
    <div className="grid gap-3 sm:grid-cols-2" data-testid={`agent-llm-${agent}`}>
      <SelectField
        ref={providerRef}
        id={`${idPrefix}-provider`}
        label={label}
        hint={note}
        error={errors?.provider}
        value={value.provider}
        onChange={(e) => {
          const provider = e.target.value as LlmProvider | ''
          const option = options.find((p) => p.provider === provider)
          onChange({ provider, model: option ? startModel(option) : '' })
        }}
      >
        <option value="">{USE_PROJECT_DEFAULT}</option>
        {offered.map((p) => (
          <option key={p.provider} value={p.provider}>
            {llmProviderLabels[p.provider]}
            {p.usable ? '' : ' (no usable key)'}
          </option>
        ))}
      </SelectField>
      {value.provider !== '' && (
        <ModelPicker
          key={value.provider}
          id={`${idPrefix}-model`}
          label={`${label} model`}
          catalog={chosen?.catalog ?? []}
          connectionId={connectionIdFor(value.provider)}
          showListStatus={false}
          value={value.model}
          onChange={(model) => {
            onChange({ ...value, model })
          }}
          error={errors?.model}
        />
      )}
    </div>
  )
}

/** "Only providers you have a key for are offered." with the link to add one (FR-607). */
export function AddKeyNote({ onClick }: { onClick?: () => void }) {
  return (
    <p className="text-sm text-muted-foreground">
      Only providers you have a valid key for are offered.{' '}
      <Link to="/settings/connections" className="text-primary underline underline-offset-4" onClick={onClick}>
        Add a key
      </Link>{' '}
      in Connections to offer another.
    </p>
  )
}
