import type { Schemas } from '../../../api/client'
import { Alert } from '../../../components/ui/alert'
import { SelectField } from '../../../components/ui/select-field'
import { useLlmProviders } from '../../connections/connections-api'
import { USE_PROJECT_DEFAULT, startModel } from '../../projects/agent-llm-choice'
import { llmProviderLabels, llmProviderValues } from '../../projects/llm-provider-labels'
import { fromCatalog } from '../../projects/model-options'
import { ModelPicker, ModelRetirementBadge } from '../../projects/model-picker'
import type { PackAgent } from '../pack-api'

type LlmProvider = Schemas['LlmProvider']

/**
 * FR-609: the agent's LLM in the editor: '' = the project default; a provider with a model; or `legacy`, a model saved
 * before 1.1.0 that the catalog couldn't match to a provider (kept, with the API's `llmWarning`, until changed).
 */
export interface AgentLlmDraft {
  provider: LlmProvider | '' | 'legacy'
  model: string
}

export const initialAgentLlm = (item: PackAgent | undefined): AgentLlmDraft =>
  item?.llm
    ? { provider: item.llm.provider, model: item.llm.model }
    : item?.model
      ? { provider: 'legacy', model: item.model }
      : { provider: '', model: '' }

/**
 * The request fields: `llm` with the provider and model. The project default is `llm: null` on a new agent and
 * `useProjectDefault: true` on an update (an update without either keeps the saved choice). A kept pre-1.1.0 model is
 * sent back as `model` alone, so saving other fields doesn't drop it.
 */
export function agentLlmRequest(
  draft: AgentLlmDraft,
  item: PackAgent | undefined,
): { model: string | null; llm?: Schemas['AgentLlmChoiceDto'] | null; useProjectDefault?: true } {
  if (draft.provider === 'legacy') {
    return { model: item?.model ?? (draft.model || null) }
  }
  if (draft.provider === '') {
    return item ? { model: null, useProjectDefault: true } : { model: null, llm: null }
  }
  return { model: null, llm: { provider: draft.provider, model: draft.model.trim() } }
}

/**
 * FR-609: "LLM": Use project default, or a provider and a model from its catalog (the searchable picker flags retiring
 * models, FR-603). Any provider enabled on this server can be chosen: the project that runs the pack binds the
 * connection. A saved model the catalog didn't match shows the API's warning. Read-only members see the choice.
 */
export function AgentLlmField({
  ids,
  value,
  onChange,
  item,
  readOnly,
  errors,
}: {
  ids: { provider: string; model: string }
  value: AgentLlmDraft
  onChange: (value: AgentLlmDraft) => void
  item: PackAgent | undefined
  readOnly: boolean
  errors: { provider?: string | undefined; model?: string | undefined }
}) {
  const providers = useLlmProviders()
  const options = providers.data ?? []
  // Without the catalog (it couldn't load), every provider is offered and the model id is typed.
  const offered: readonly LlmProvider[] = providers.isError ? llmProviderValues : options.map((p) => p.provider)
  const chosen = value.provider === '' || value.provider === 'legacy' ? undefined : options.find((p) => p.provider === value.provider)
  const catalog = chosen?.catalog ?? []
  const warning = value.provider === 'legacy' ? item?.llmWarning : null
  const hint =
    'The provider and model this agent runs on. Use project default follows the project’s LLM settings; another provider needs a connection bound in the project that runs the pack.'

  if (readOnly) {
    const m = catalog.find((c) => c.id === value.model)
    return (
      <div className="flex flex-col gap-1" data-testid="agent-llm">
        <span className="text-sm font-medium">LLM</span>
        <p className="flex flex-wrap items-center gap-2 text-sm">
          {value.provider === '' ? (
            USE_PROJECT_DEFAULT
          ) : (
            <>
              {value.provider !== 'legacy' && <span>{llmProviderLabels[value.provider]}</span>}
              <span className="font-mono">{value.model}</span>
              <ModelRetirementBadge model={m ? fromCatalog(m) : undefined} />
            </>
          )}
        </p>
        {warning && <p className="text-sm text-muted-foreground">{warning}</p>}
      </div>
    )
  }

  return (
    <div className="flex flex-col gap-3">
      <SelectField
        id={ids.provider}
        label="LLM"
        hint={hint}
        error={errors.provider}
        value={value.provider}
        onChange={(e) => {
          const provider = e.target.value as AgentLlmDraft['provider']
          const option = options.find((p) => p.provider === provider)
          onChange(
            provider === 'legacy'
              ? { provider, model: item?.model ?? '' }
              : { provider, model: option ? startModel(option) : '' },
          )
        }}
      >
        <option value="">{USE_PROJECT_DEFAULT}</option>
        {item?.llm === null && item.model && <option value="legacy">Keep {item.model} (not matched to a provider)</option>}
        {offered.map((p) => (
          <option key={p} value={p}>
            {llmProviderLabels[p]}
          </option>
        ))}
        {value.provider !== '' && value.provider !== 'legacy' && !offered.includes(value.provider) && (
          <option value={value.provider}>
            {llmProviderLabels[value.provider]}
            {providers.isSuccess ? ' (turned off on this server)' : ''}
          </option>
        )}
      </SelectField>
      {warning && (
        <Alert tone="warning" title="This model isn’t matched to a provider">
          <p>{warning}</p>
        </Alert>
      )}
      {providers.isError && (
        <p className="text-sm text-muted-foreground" data-testid="agent-model-catalog-error">
          The model catalog couldn&apos;t load, so enter a model id.
        </p>
      )}
      {value.provider !== '' && value.provider !== 'legacy' && (
        <ModelPicker
          key={value.provider}
          id={ids.model}
          label="Model"
          hint={`A ${llmProviderLabels[value.provider]} model. Search the catalog or enter any id.`}
          catalog={catalog}
          value={value.model}
          onChange={(model) => {
            onChange({ ...value, model })
          }}
          error={errors.model}
        />
      )}
    </div>
  )
}
