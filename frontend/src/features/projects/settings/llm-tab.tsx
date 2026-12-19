import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { Controller, useForm, useWatch, type UseFormSetError } from 'react-hook-form'
import { toast } from 'sonner'

import type { Schemas } from '../../../api/client'
import { Alert, ErrorSummary } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { buttonClasses } from '../../../components/ui/button-classes'
import { fieldErrorSummary } from '../../../components/ui/form-errors'
import { SelectField } from '../../../components/ui/select-field'
import { ErrorState, LoadingState } from '../../../components/ui/states'
import { applyFieldErrors, errorMessage, isApiError, llmRefusal, llmRefusalLine } from '../../../lib/errors'
import { Link } from '../../../lib/navigation'
import { connectionLabel, credentialStatusLabels } from '../../connections/connection-format'
import { useLlmConnections, useLlmProviders, type LlmCredential } from '../../connections/connections-api'
import { llmProviderLabels } from '../llm-provider-labels'
import { ModelPicker } from '../model-picker'
import { useLlmSettings, useUpdateLlmSettings, type LlmSettings } from '../projects-api'
import { AgentsFieldset, OtherConnections } from './llm-agents-section'
import {
  agentErrorSummary,
  agentsRequest,
  connectionsRequest,
  fieldIds,
  isKeyed,
  llmSchema,
  providerTurnedOff,
  toValues,
  TURNED_OFF,
  type LlmValues,
} from './llm-form-model'
import { BindingSummary, KeyWarning } from './llm-parts'
import { LlmReadOnly } from './llm-read-only'

type LlmProvider = Schemas['LlmProvider']

/**
 * FR-610: a refusal of the save (409 PROVIDER_NOT_CONFIGURED or MODEL_UNAVAILABLE) on the agents it names: the
 * provider field for a missing connection, the model field for a retired model. Returns the lines for agents not in
 * the form (none on a Build project).
 */
function applyRefusal(error: unknown, setError: UseFormSetError<LlmValues>, agentKeys: readonly string[]): string[] {
  const refusal = llmRefusal(error)
  if (!refusal) {
    return []
  }
  const unmatched: string[] = []
  for (const a of refusal.agents) {
    const line = llmRefusalLine(refusal.code, a)
    if (agentKeys.includes(a.agent)) {
      setError(`agents.${a.agent}.${refusal.code === 'MODEL_UNAVAILABLE' ? 'model' : 'provider'}`, { type: 'server', message: line })
    } else {
      unmatched.push(line)
    }
  }
  return unmatched
}

function LlmForm({ projectId, llm, canBind, variant }: { projectId: string; llm: LlmSettings; canBind: boolean; variant: LlmVariant }) {
  const update = useUpdateLlmSettings(projectId)
  const unbind = useUpdateLlmSettings(projectId)
  const connections = useLlmConnections(canBind)
  // FR-158: the model catalogs (enabled providers only) and, FR-607, which providers the caller can use.
  const catalogs = useLlmProviders()
  const turnedOff = providerTurnedOff(llm)
  // FR-608: an engine project's agents choose in the pack; only a Build project lists its agents here.
  const agentKeys = variant === 'build' ? llm.agentKeys : []
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const [initial, setInitial] = useState(() => toValues(llm))
  const {
    register,
    handleSubmit,
    setError,
    setValue,
    getValues,
    reset,
    control,
    formState: { errors, isSubmitted },
  } = useForm<LlmValues>({ resolver: zodResolver(llmSchema), defaultValues: initial })

  const provider = useWatch({ control, name: 'provider' })
  const credentialId = useWatch({ control, name: 'credentialId' })
  const statusOf = (p: LlmProvider | '') => llm.providers.find((s) => s.provider === p)
  const catalogOf = (p: LlmProvider | '') => catalogs.data?.find((o) => o.provider === p)?.catalog ?? []
  const providerField = register('provider')
  const binding = llm.binding

  // The picker offers the caller's own connections for the chosen provider, plus the current binding (possibly
  // another Owner's) so keeping it doesn't need a change.
  const own: LlmCredential[] = (connections.data?.credentials ?? []).filter((c) => c.provider === provider)
  const showCurrent = binding !== null && binding.provider === provider && !own.some((c) => c.id === binding.credentialId)
  const optionIds = new Set([...own.map((c) => c.id), ...(showCurrent ? [binding.credentialId] : [])])
  const effectiveCredential = optionIds.has(credentialId) ? credentialId : ''
  const selected = own.find((c) => c.id === effectiveCredential)
  // FR-603: the models list comes from the chosen key when it's the caller's own (the endpoint is the key owner's).
  const modelsConnection = isKeyed(provider) && selected ? selected.id : null

  const saved = (s: LlmSettings) => {
    const values = toValues(s)
    setInitial(values)
    reset(values)
  }

  const onSubmit = handleSubmit((v) => {
    setServerErrors([])
    if (v.provider === '') {
      return
    }
    const body: Schemas['UpdateLlmSettingsRequest'] = {
      provider: v.provider,
      defaultModel: v.defaultModel.trim(),
      // FR-607: the agents' own choices replace the stored ones; the rest use the project default.
      ...(agentKeys.length > 0 ? { agents: agentsRequest(v) } : {}),
    }
    const otherConnections = canBind ? connectionsRequest(v, initial, v.provider) : []
    if (otherConnections.length > 0) {
      body.connections = otherConnections
    }
    const initialCredential = binding?.credentialId ?? ''
    const next = isKeyed(v.provider) && optionIds.has(v.credentialId) ? v.credentialId : ''
    if (canBind && next !== initialCredential) {
      body.credentialId = next === '' ? null : next
    }
    update.mutate(body, {
      onSuccess: (s) => {
        saved(s)
        toast.success('LLM settings saved.')
      },
      onError: (error) => {
        if (isApiError(error, 'LLM_PROVIDER_UNAVAILABLE')) {
          // FR-157: turned off since the page loaded (or not usable): choose another.
          setError('provider', { type: 'server', message: errorMessage(error, 'llmBinding') })
          return
        }
        if (isApiError(error, 'CREDENTIAL_NOT_OWNER') || isApiError(error, 'NOT_FOUND')) {
          setError('credentialId', { type: 'server', message: errorMessage(error, 'llmBinding') })
          return
        }
        if (llmRefusal(error)) {
          setServerErrors(applyRefusal(error, setError, agentKeys))
          return
        }
        const unmatched = applyFieldErrors(error, setError, ['provider', 'defaultModel', 'credentialId'])
        setServerErrors(
          unmatched.length > 0 ? unmatched : isApiError(error, 'VALIDATION') ? [] : [errorMessage(error, 'llmBinding')],
        )
      },
    })
  })

  const doUnbind = () => {
    setServerErrors([])
    unbind.mutate(
      { credentialId: null },
      {
        onSuccess: (s) => {
          reset({ ...getValues(), credentialId: s.binding?.credentialId ?? '' })
          toast.success('Connection unbound.')
        },
        onError: (error) => {
          setServerErrors([errorMessage(error, 'llmBinding')])
        },
      },
    )
  }

  const current = statusOf(provider)
  const summary = [
    ...serverErrors.map((message) => ({ message })),
    ...(isSubmitted || errors.agents ? [...fieldErrorSummary(errors, fieldIds), ...agentErrorSummary(errors, agentKeys)] : []),
  ]

  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} aria-labelledby="llm-title" className="max-w-2xl">
      <h2 id="llm-title" className="mb-4 text-xl">
        LLM
      </h2>
      <ErrorSummary title="We couldn't save the LLM settings" errors={summary} />
      <div className="mt-2 flex flex-col gap-5">
        {variant === 'engine' && (
          <p className="text-sm text-muted-foreground" data-testid="llm-engine-note">
            Every agent of the pack uses this default unless its own LLM is set in the pack&apos;s agent editor.
          </p>
        )}
        {turnedOff && (
          <Alert tone="warning" title="Provider turned off">
            <p>
              {TURNED_OFF} The project was set to {llmProviderLabels[llm.provider]}, so its agent runs fail until you save
              another provider.
            </p>
          </Alert>
        )}
        <SelectField
          id={fieldIds.provider}
          label="Provider"
          hint="The project default. Hosted providers use the connection bound below. Ollama and Fake need no key."
          error={errors.provider?.message}
          {...providerField}
          onChange={(e) => {
            const previous = statusOf(getValues('provider'))
            void providerField.onChange(e)
            const nextStatus = statusOf(getValues('provider'))
            const modelNow = getValues('defaultModel').trim()
            // A turned-off provider's model doesn't carry over (FR-157).
            if (nextStatus && (turnedOff || modelNow === '' || modelNow === previous?.defaultModel)) {
              setValue('defaultModel', nextStatus.defaultModel)
            }
          }}
        >
          {provider === '' && (
            <option value="" disabled>
              Choose a provider
            </option>
          )}
          {llm.providers.map((p) => (
            <option key={p.provider} value={p.provider}>
              {llmProviderLabels[p.provider]}
            </option>
          ))}
        </SelectField>

        <fieldset className="flex flex-col gap-3 rounded-xl border border-border/60 p-4">
          <legend className="px-1 text-sm font-medium">Connection</legend>
          {binding && <BindingSummary binding={binding} />}
          {provider === '' ? (
            <p className="text-sm text-muted-foreground">Choose a provider first.</p>
          ) : !isKeyed(provider) ? (
            <p className="text-sm text-muted-foreground">{llmProviderLabels[provider]} needs no key.</p>
          ) : canBind ? (
            <>
              {connections.isPending && <LoadingState label="Loading your connections…" />}
              {connections.isError && (
                <ErrorState error={connections.error} title="Your connections couldn't load" onRetry={() => void connections.refetch()} />
              )}
              {connections.isSuccess && (
                <SelectField
                  id={fieldIds.credentialId}
                  label={`${llmProviderLabels[provider]} connection`}
                  hint="Bind one of your own keys. Every run of this project uses it, whoever starts the run."
                  error={errors.credentialId?.message}
                  value={effectiveCredential}
                  {...register('credentialId')}
                >
                  <option value="">No connection</option>
                  {showCurrent && (
                    <option value={binding.credentialId}>
                      {connectionLabel(binding)} · connected by {binding.boundBy.name}
                    </option>
                  )}
                  {own.map((c) => (
                    <option key={c.id} value={c.id}>
                      {connectionLabel(c)}
                      {c.status === 'valid' ? '' : ` (${credentialStatusLabels[c.status].toLowerCase()})`}
                    </option>
                  ))}
                </SelectField>
              )}
              {connections.isSuccess && own.length === 0 && (
                <p className="text-sm text-muted-foreground">You have no {llmProviderLabels[provider]} keys yet.</p>
              )}
              {selected?.status === 'invalid' && (
                <p className="text-sm text-destructive">The provider rejected this key; runs with it will fail.</p>
              )}
              <div className="flex flex-wrap items-center gap-2">
                <Link to="/settings/connections" className={buttonClasses('secondary')}>
                  Add a key in Connections
                </Link>
                {binding && (
                  <Button variant="ghost" pending={unbind.isPending} pendingLabel="Unbinding…" onClick={doUnbind}>
                    Unbind
                  </Button>
                )}
              </div>
            </>
          ) : (
            <p className="text-sm text-muted-foreground">Only project Owners can bind or unbind a connection.</p>
          )}
          {provider !== '' && isKeyed(provider) && <KeyWarning llm={llm} provider={provider} binding={binding} />}
        </fieldset>

        {catalogs.isPending ? (
          <LoadingState label="Loading the model catalog…" />
        ) : (
          <>
            {catalogs.isError && (
              <p className="text-sm text-muted-foreground">The model catalog couldn&apos;t load, so enter model ids.</p>
            )}
            {/* FR-159, FR-603: the searchable model picker; keyed by provider so it resets. */}
            <Controller
              key={`default-${provider}`}
              control={control}
              name="defaultModel"
              render={({ field }) => (
                <ModelPicker
                  ref={field.ref}
                  id={fieldIds.defaultModel}
                  label="Default model"
                  hint={
                    current?.defaultModel
                      ? `The system default for ${llmProviderLabels[current.provider]} is ${current.defaultModel}.`
                      : undefined
                  }
                  catalog={catalogOf(provider)}
                  connectionId={modelsConnection}
                  value={field.value}
                  onChange={field.onChange}
                  onBlur={field.onBlur}
                  error={errors.defaultModel?.message}
                />
              )}
            />
          </>
        )}
        {agentKeys.length > 0 && (
          <AgentsFieldset llm={llm} control={control} errors={errors} options={catalogs.data} own={connections.data?.credentials ?? []} />
        )}
        <OtherConnections llm={llm} control={control} own={connections.data?.credentials} canBind={canBind} />
      </div>
      <div className="mt-6">
        <Button type="submit" pending={update.isPending} pendingLabel="Saving…">
          Save LLM settings
        </Button>
      </div>
    </form>
  )
}

/** A Build project's settings (agents listed, FR-607) or an engine project's (default and connections only, FR-608). */
export type LlmVariant = 'build' | 'engine'

/**
 * Settings → LLM (FR-9, FR-22, FR-79, FR-606–FR-608). Every member can read it (GET /settings/llm). Owners pick the
 * default provider and model, each Build agent's Use project default or own provider and model, and the connection
 * bound for each provider; everyone else sees "Anthropic · connected by Ana (••••a1b2)". `canEdit` is the
 * changeSettings capability (Owners and Admins); binding additionally needs the API's `canBind`.
 */
export function LlmTab({ projectId, canEdit, variant = 'build' }: { projectId: string; canEdit: boolean; variant?: LlmVariant }) {
  const settings = useLlmSettings(projectId)
  if (settings.isPending) {
    return <LoadingState label="Loading the LLM settings…" />
  }
  if (settings.isError) {
    return <ErrorState error={settings.error} onRetry={() => void settings.refetch()} title="The LLM settings couldn't load" />
  }
  const llm = settings.data
  const shown = variant === 'engine' ? { ...llm, agentKeys: [] } : llm
  return canEdit || llm.canBind ? (
    <LlmForm projectId={projectId} llm={shown} canBind={llm.canBind} variant={variant} />
  ) : (
    <LlmReadOnly llm={shown} />
  )
}
