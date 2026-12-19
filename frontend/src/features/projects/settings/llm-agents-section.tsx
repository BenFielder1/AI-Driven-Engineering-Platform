import { Controller, useWatch, type Control, type FieldErrors } from 'react-hook-form'

import type { Schemas } from '../../../api/client'
import { Alert } from '../../../components/ui/alert'
import { SelectField } from '../../../components/ui/select-field'
import { LoadingState } from '../../../components/ui/states'
import { connectionLabel, credentialStatusLabels } from '../../connections/connection-format'
import type { LlmCredential, LlmProviderOption } from '../../connections/connections-api'
import { AddKeyNote, AgentLlmChoice, someProviderNeedsKey } from '../agent-llm-choice'
import { llmProviderLabels } from '../llm-provider-labels'
import type { LlmSettings } from '../projects-api'
import { agentFieldPrefix, connectionFieldId, isKeyed, type LlmValues } from './llm-form-model'
import { BindingSummary, usedByText } from './llm-parts'

type LlmProvider = Schemas['LlmProvider']

/**
 * The connection whose key lists a provider's models (FR-603): the caller's own connection chosen or bound for it, else
 * their first valid one; `null` falls back to the catalog (another Owner's key is never asked).
 */
export function modelsConnection(own: readonly LlmCredential[], provider: LlmProvider, chosen: string): string | null {
  const mine = own.filter((c) => c.provider === provider)
  return (mine.find((c) => c.id === chosen) ?? mine.find((c) => c.status !== 'invalid'))?.id ?? null
}

/**
 * FR-607: "Model per agent": each Build agent's Use project default, or a provider and model. Only providers the
 * Owner can use are offered, with a link to add a key.
 */
export function AgentsFieldset({
  llm,
  control,
  errors,
  options,
  own,
}: {
  llm: LlmSettings
  control: Control<LlmValues>
  errors: FieldErrors<LlmValues>
  options: readonly LlmProviderOption[] | undefined
  own: readonly LlmCredential[]
}) {
  const connections = useWatch({ control, name: 'connections' })
  const credentialId = useWatch({ control, name: 'credentialId' })
  const provider = useWatch({ control, name: 'provider' })
  return (
    <fieldset className="flex flex-col gap-4 rounded-xl border border-border/60 p-4">
      <legend className="px-1 text-sm font-medium">Model per agent</legend>
      <p className="text-sm text-muted-foreground">
        Every agent uses the project default unless you choose a provider and model for it here.
      </p>
      {options === undefined ? (
        <LoadingState label="Loading the AI providers…" />
      ) : (
        <>
          {llm.agentKeys.map((agent) => (
            <Controller
              key={agent}
              control={control}
              name={`agents.${agent}`}
              render={({ field }) => (
                <AgentLlmChoice
                  providerRef={field.ref}
                  idPrefix={agentFieldPrefix(agent)}
                  agent={agent}
                  value={field.value}
                  onChange={field.onChange}
                  options={options}
                  connectionIdFor={(p) => modelsConnection(own, p, p === provider ? credentialId : (connections[p] ?? ''))}
                  errors={{ provider: errors.agents?.[agent]?.provider?.message, model: errors.agents?.[agent]?.model?.message }}
                />
              )}
            />
          ))}
          {someProviderNeedsKey(options) && <AddKeyNote />}
        </>
      )}
    </fieldset>
  )
}

/**
 * FR-607, FR-608: the one connection the project binds for each provider its agents use other than the default. Owners
 * pick one of their own keys (or keep another Owner's); with none chosen, saving binds the Owner's newest valid key.
 */
export function OtherConnections({
  llm,
  control,
  own,
  canBind,
}: {
  llm: LlmSettings
  control: Control<LlmValues>
  own: readonly LlmCredential[] | undefined
  canBind: boolean
}) {
  const agents = useWatch({ control, name: 'agents' })
  const provider = useWatch({ control, name: 'provider' })
  const used = new Map<LlmProvider, string[]>()
  for (const c of llm.connections) {
    if (c.provider !== provider && (llm.agentKeys.length === 0 || c.binding !== null)) {
      used.set(c.provider, llm.agentKeys.length === 0 ? [...c.usedBy] : [])
    }
  }
  for (const [agent, c] of Object.entries(agents)) {
    if (c.provider !== '' && c.provider !== provider) {
      used.set(c.provider, [...(used.get(c.provider) ?? []), agent])
    }
  }
  const providers = [...used.keys()]
  if (providers.length === 0) {
    return null
  }
  return (
    <fieldset className="flex flex-col gap-4 rounded-xl border border-border/60 p-4">
      <legend className="px-1 text-sm font-medium">Other providers&apos; connections</legend>
      <p className="text-sm text-muted-foreground">The project binds one connection per provider. Every run of an agent on it uses that key.</p>
      {providers.map((p) => {
        const dto = llm.connections.find((c) => c.provider === p)
        const binding = dto?.binding ?? null
        const mine = (own ?? []).filter((c) => c.provider === p)
        const showCurrent = binding !== null && !mine.some((c) => c.id === binding.credentialId)
        const name = llmProviderLabels[p]
        return (
          <div key={p} className="flex flex-col gap-2" data-testid={`llm-other-connection-${p}`}>
            <h3 className="text-sm font-medium">{name}</h3>
            {usedByText(used.get(p) ?? []) && <p className="text-sm text-muted-foreground">{usedByText(used.get(p) ?? [])}</p>}
            {binding && <BindingSummary binding={binding} testId={`llm-binding-${p}`} />}
            {!isKeyed(p) ? (
              <p className="text-sm text-muted-foreground">{name} needs no key.</p>
            ) : canBind && own ? (
              <Controller
                control={control}
                name={`connections.${p}`}
                render={({ field }) => (
                  <SelectField
                    ref={field.ref}
                    id={connectionFieldId(p)}
                    label={`${name} connection`}
                    value={field.value ?? ''}
                    onChange={field.onChange}
                    onBlur={field.onBlur}
                    hint={binding ? undefined : mine.length > 0 ? `With none chosen, saving binds your newest valid ${name} key.` : undefined}
                  >
                    <option value="">{binding ? 'No connection' : 'Choose when saving'}</option>
                    {showCurrent && (
                      <option value={binding.credentialId}>
                        {connectionLabel(binding)} · connected by {binding.boundBy.name}
                      </option>
                    )}
                    {mine.map((c) => (
                      <option key={c.id} value={c.id}>
                        {connectionLabel(c)}
                        {c.status === 'valid' ? '' : ` (${credentialStatusLabels[c.status].toLowerCase()})`}
                      </option>
                    ))}
                  </SelectField>
                )}
              />
            ) : null}
            {isKeyed(p) && !binding && dto?.configured !== true && mine.length === 0 && (
              <Alert tone="warning">
                <p>
                  No {name} connection is bound, so starting a run with these agents is refused and nothing runs. Add a {name} key in
                  Connections, or set them to Use project default.
                </p>
              </Alert>
            )}
          </div>
        )
      })}
    </fieldset>
  )
}
