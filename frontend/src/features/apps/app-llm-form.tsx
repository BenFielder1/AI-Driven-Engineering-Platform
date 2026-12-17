import { zodResolver } from '@hookform/resolvers/zod'
import { useRef, useState, type Ref } from 'react'
import { Controller, useForm, useWatch } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { panelClass } from '../../components/shared/panel-class'
import { Alert, ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { fieldErrorSummary } from '../../components/ui/form-errors'
import { SelectField } from '../../components/ui/select-field'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { applyFieldErrors, errorMessage, isApiError } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { connectionLabel } from '../connections/connection-format'
import { useLlmProviders, type LlmProviderOption } from '../connections/connections-api'
import { llmProviderLabels } from '../projects/labels'
import { llmProviderValues } from '../projects/llm-provider-labels'
import { ModelPicker } from '../projects/model-picker'
import { initialModel } from '../projects/wizard-llm'
import { bindingStatus, hasBinding, needsConnection, unusableReason } from './app-llm-model'
import { useAppLlmBinding, useSetAppLlmBinding, type AppLlmBinding } from './llm-api'

const MODEL_MAX = 200

const schema = z
  .object({
    /** '' until one is chosen, or when the saved provider is turned off on this server. */
    provider: z.enum([...llmProviderValues, '']).refine((v) => v.length > 0, { error: 'Choose a provider.' }),
    model: z
      .string()
      .refine((v) => v.trim() !== '', { error: 'Choose or enter a model.' })
      .refine((v) => v.trim().length <= MODEL_MAX, { error: `Model ids are at most ${String(MODEL_MAX)} characters.` }),
    /** The owner's connection id, or '' (keyless providers take none). */
    credentialId: z.string(),
  })
  .refine((v) => !needsConnection(v.provider) || v.credentialId !== '', {
    path: ['credentialId'],
    error: 'Choose one of your connections for this provider.',
  })

type Values = z.infer<typeof schema>

const namesCredential = (fieldErrors: Record<string, string[]>) => Object.keys(fieldErrors).some((k) => k.toLowerCase() === 'credentialid')

export const appLlmFieldIds = { provider: 'app-llm-provider', model: 'app-llm-model', credentialId: 'app-llm-connection' } as const

/** The form's values for a saved binding: a provider turned off on this server, or a connection no longer offered, is ''. */
function toValues(b: AppLlmBinding, providers: readonly LlmProviderOption[]): Values {
  const option = providers.find((p) => p.provider === b.provider)
  if (!option || !hasBinding(b)) {
    return { provider: '', model: '', credentialId: '' }
  }
  const offered = option.connections.some((c) => c.id === b.credentialId)
  return { provider: option.provider, model: b.model, credentialId: offered && b.credentialId !== null ? b.credentialId : '' }
}

/** FR-497: the current binding as the overview says it, with the `usable: false` warning. Focused after save and clear. */
function CurrentBinding({ binding, turnedOff, ref }: { binding: AppLlmBinding; turnedOff: boolean; ref: Ref<HTMLDivElement> }) {
  const reason = unusableReason(binding)
  return (
    <div ref={ref} tabIndex={-1} className="flex flex-col gap-2 rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring" data-testid="app-llm-current">
      <p className="text-sm">
        <span className="font-medium">Current: </span>
        {bindingStatus(binding)}
      </p>
      {turnedOff && hasBinding(binding) ? (
        <Alert tone="warning" title="Provider turned off">
          <p>
            {llmProviderLabels[binding.provider]} is turned off on this server, so the app&apos;s runs can&apos;t use it.
            Choose another provider.
          </p>
        </Alert>
      ) : (
        reason !== null && (
          <Alert tone="warning" title="Runs can't start with this binding">
            <p>{reason}</p>
          </Alert>
        )
      )}
    </div>
  )
}

function LlmBindingForm({ appId, binding, providers }: { appId: string; binding: AppLlmBinding; providers: readonly LlmProviderOption[] }) {
  const save = useSetAppLlmBinding(appId)
  const clear = useSetAppLlmBinding(appId)
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const [confirmClear, setConfirmClear] = useState(false)
  const currentRef = useRef<HTMLDivElement>(null)
  const {
    register,
    handleSubmit,
    setError,
    clearErrors,
    setValue,
    reset,
    control,
    formState: { errors, isSubmitted },
  } = useForm<Values>({ resolver: zodResolver(schema), defaultValues: toValues(binding, providers) })

  const provider = useWatch({ control, name: 'provider' })
  const option = providers.find((p) => p.provider === provider)
  const connections = option?.connections ?? []
  const credentialId = useWatch({ control, name: 'credentialId' })
  // FR-603: the model picker lists what the chosen connection's key can use (the owner's own connection).
  const modelsConnection = option && needsConnection(option.provider) && connections.some((c) => c.id === credentialId) ? credentialId : null
  const turnedOff = hasBinding(binding) && !providers.some((p) => p.provider === binding.provider)
  const providerField = register('provider')

  const saved = (next: AppLlmBinding, message: string) => {
    reset(toValues(next, providers))
    toast.success(message)
    // Focus the new state, so a screen reader hears what runs will use.
    requestAnimationFrame(() => currentRef.current?.focus())
  }

  const onValid = (v: Values) => {
    setServerErrors([])
    if (v.provider === '') {
      return
    }
    save.mutate(
      { provider: v.provider, model: v.model.trim(), credentialId: needsConnection(v.provider) ? v.credentialId : null },
      {
        onSuccess: (next) => {
          saved(next, 'LLM binding saved.')
        },
        onError: (error) => {
          // A 404 is the connection only when it names the field; otherwise the app itself is gone (generic copy).
          if (isApiError(error, 'CREDENTIAL_NOT_OWNER') || (isApiError(error, 'NOT_FOUND') && namesCredential(error.fieldErrors))) {
            setError('credentialId', { type: 'server', message: errorMessage(error, 'appLlmBinding') })
            return
          }
          if (isApiError(error, 'LLM_PROVIDER_UNAVAILABLE')) {
            setError('provider', { type: 'server', message: errorMessage(error, 'appLlmBinding') })
            return
          }
          const unmatched = applyFieldErrors(error, setError, ['provider', 'model', 'credentialId'])
          const matched = isApiError(error, 'VALIDATION') && Object.keys(error.fieldErrors).length > unmatched.length
          setServerErrors(unmatched.length > 0 ? unmatched : matched ? [] : [errorMessage(error, isApiError(error, 'NOT_FOUND') ? undefined : 'appLlmBinding')])
        },
      },
    )
  }

  const doClear = () => {
    setServerErrors([])
    clear.mutate(
      { provider: null, model: null, credentialId: null },
      {
        onSuccess: (next) => {
          setConfirmClear(false)
          saved(next, 'LLM binding cleared.')
        },
        onError: (error) => {
          setConfirmClear(false)
          setServerErrors([errorMessage(error, 'appLlmBinding')])
        },
      },
    )
  }

  const summary = [...serverErrors.map((message) => ({ message })), ...(isSubmitted ? fieldErrorSummary(errors, appLlmFieldIds) : [])]

  return (
    <>
      <form
        noValidate
        onSubmit={(e) => void handleSubmit(onValid)(e)}
        aria-labelledby="app-llm-title"
        className={cn(panelClass, 'flex flex-col gap-5 p-4')}
      >
        <div className="flex flex-col gap-1">
          <h2 id="app-llm-title" className="text-lg">
            LLM
          </h2>
          <p className="text-sm text-muted-foreground">
            Runs in this app&apos;s workspaces use this provider and model, with one of your own connections. The
            publisher&apos;s keys and this server&apos;s keys are never used.
          </p>
        </div>
        <CurrentBinding binding={binding} turnedOff={turnedOff} ref={currentRef} />
        <ErrorSummary title="We couldn't save the LLM binding" errors={summary} />
        {providers.length === 0 ? (
          <Alert tone="warning" title="No providers">
            <p>No LLM provider is turned on on this server, so the app can&apos;t have a binding yet.</p>
          </Alert>
        ) : (
          <>
            <SelectField
              id={appLlmFieldIds.provider}
              label="Provider"
              hint="Only the providers turned on on this server are listed."
              error={errors.provider?.message}
              {...providerField}
              onChange={(e) => {
                void providerField.onChange(e)
                const next = providers.find((p) => p.provider === e.target.value)
                if (next) {
                  clearErrors(['model', 'credentialId'])
                  setValue('model', initialModel(next))
                  setValue('credentialId', needsConnection(next.provider) ? (next.connections[0]?.id ?? '') : '')
                }
              }}
            >
              {provider === '' && (
                <option value="" disabled>
                  Choose a provider
                </option>
              )}
              {providers.map((p) => (
                <option key={p.provider} value={p.provider}>
                  {llmProviderLabels[p.provider]}
                </option>
              ))}
            </SelectField>

            {option && (
              <Controller
                key={`model-${option.provider}`}
                control={control}
                name="model"
                render={({ field }) => (
                  <ModelPicker
                    ref={field.ref}
                    id={appLlmFieldIds.model}
                    label="Model"
                    hint={option.defaultModel ? `The system default for ${llmProviderLabels[option.provider]} is ${option.defaultModel}.` : undefined}
                    catalog={option.catalog}
                    connectionId={modelsConnection}
                    value={field.value}
                    onChange={field.onChange}
                    onBlur={field.onBlur}
                    error={errors.model?.message}
                  />
                )}
              />
            )}

            {option && needsConnection(option.provider) && (
              <fieldset className="flex flex-col gap-3 rounded-xl border border-border/60 p-4">
                <legend className="px-1 text-sm font-medium">Connection</legend>
                {connections.length > 0 ? (
                  <SelectField
                    id={appLlmFieldIds.credentialId}
                    label={`${llmProviderLabels[option.provider]} connection`}
                    hint="One of your own keys. Every run of this app uses it."
                    error={errors.credentialId?.message}
                    {...register('credentialId')}
                  >
                    <option value="" disabled>
                      Choose a connection
                    </option>
                    {connections.map((c) => (
                      <option key={c.id} value={c.id}>
                        {connectionLabel(c)}
                      </option>
                    ))}
                  </SelectField>
                ) : (
                  <div className="flex flex-col gap-1">
                    <p className="text-sm">You have no {llmProviderLabels[option.provider]} connections yet.</p>
                    {errors.credentialId?.message && (
                      <p id={appLlmFieldIds.credentialId} tabIndex={-1} className="text-sm text-destructive">
                        {errors.credentialId.message}
                      </p>
                    )}
                  </div>
                )}
                <div>
                  <Link to="/settings/connections" className={buttonClasses('secondary')}>
                    Add a connection
                  </Link>
                </div>
              </fieldset>
            )}
            {option && !needsConnection(option.provider) && (
              <p className="text-sm text-muted-foreground">{llmProviderLabels[option.provider]} needs no key.</p>
            )}
          </>
        )}
        <div className="flex flex-wrap gap-2">
          {providers.length > 0 && (
            <Button type="submit" pending={save.isPending} pendingLabel="Saving…">
              Save LLM binding
            </Button>
          )}
          {hasBinding(binding) && (
            <Button
              variant="ghost"
              onClick={() => {
                setConfirmClear(true)
              }}
            >
              Clear binding
            </Button>
          )}
        </div>
      </form>
      <ConfirmDialog
        open={confirmClear}
        title="Clear the LLM binding?"
        confirmLabel="Clear binding"
        pendingLabel="Clearing…"
        pending={clear.isPending}
        destructive
        onConfirm={doClear}
        onCancel={() => {
          setConfirmClear(false)
        }}
      >
        New runs of this app are refused with PROVIDER_NOT_CONFIGURED until you set a binding again.
      </ConfirmDialog>
    </>
  )
}

/**
 * The app's Settings → LLM (FR-497, §4.115): provider (only the ones this server turns on, from GET /api/llm/providers),
 * a model from that provider's catalog, and, for a hosted provider, one of the owner's own connections for it. Save
 * and clear; an unusable binding shows why. Errors map through `errorMessage(…, 'appLlmBinding')`.
 */
export function AppLlmSettings({ appId }: { appId: string }) {
  const binding = useAppLlmBinding(appId)
  const providers = useLlmProviders()
  if (binding.isPending || providers.isPending) {
    return <LoadingState label="Loading the LLM binding…" />
  }
  if (binding.isError) {
    return <ErrorState error={binding.error} onRetry={() => void binding.refetch()} title="The LLM binding couldn't load" />
  }
  if (providers.isError) {
    return <ErrorState error={providers.error} onRetry={() => void providers.refetch()} title="The LLM providers couldn't load" />
  }
  return <LlmBindingForm appId={appId} binding={binding.data} providers={providers.data} />
}
