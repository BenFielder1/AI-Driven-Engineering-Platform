import { useCallback, useEffect, useState } from 'react'
import type { UseFormGetValues, UseFormSetValue } from 'react-hook-form'

import { type LlmProviderOption, useLlmProviders } from '../connections/connections-api'
import type { WizardValues } from './schemas'
import { saveWizardDraft } from './wizard-draft'
import { defaultLlmProvider, initialModel, llmValuesFor, showsConnectionPicker } from './wizard-llm'

/** FR-436: the wizard's AI model section state (FR-158, FR-159). */
export function useWizardLlm({
  draft,
  getValues,
  setValue,
  step,
}: {
  draft: unknown
  getValues: UseFormGetValues<WizardValues>
  setValue: UseFormSetValue<WizardValues>
  step: number
}) {
  // FR-158, FR-159: the AI model section. Keep a usable chosen provider (filling in its connection and model), else
  // preselect the default one. An unusable provider is never preselected.
  const llmProviders = useLlmProviders()
  const llmOptions = llmProviders.data
  // Back from Connections, the cached list may predate the new connection: refetch it, and wait for that answer
  // before keeping or replacing the intended provider.
  const [mountedAt] = useState(() => Date.now())
  const { refetch: refetchLlmProviders } = llmProviders
  useEffect(() => {
    if (draft) {
      void refetchLlmProviders()
    }
  }, [draft, refetchLlmProviders])
  const settledLlmOptions = !draft || llmProviders.dataUpdatedAt >= mountedAt ? llmOptions : undefined
  const applyLlm = useCallback(
    (values: ReturnType<typeof llmValuesFor>) => {
      for (const [field, value] of Object.entries(values) as [keyof typeof values, string][]) {
        setValue(field, value)
      }
    },
    [setValue],
  )
  useEffect(() => {
    if (!settledLlmOptions) {
      return
    }
    const current = settledLlmOptions.find((p) => p.provider === getValues('llmProvider'))
    if (current?.usable) {
      const credential = getValues('llmCredentialId')
      if (showsConnectionPicker(current) && !current.connections.some((c) => c.id === credential)) {
        setValue('llmCredentialId', current.connections[0]?.id ?? '')
      } else if (!showsConnectionPicker(current) && credential) {
        setValue('llmCredentialId', '')
      }
      if (!getValues('llmDefaultModel').trim()) {
        setValue('llmDefaultModel', initialModel(current))
      }
      return
    }
    const fallback = defaultLlmProvider(settledLlmOptions)
    applyLlm(fallback ? llmValuesFor(fallback) : { llmProvider: '', llmCredentialId: '', llmDefaultModel: '' })
  }, [settledLlmOptions, getValues, setValue, applyLlm])

  const chooseLlmProvider = (option: LlmProviderOption) => {
    applyLlm(llmValuesFor(option))
  }

  /**
   * "Add a connection": saves the wizard, with that provider as the intended choice, before Connections opens. `null`
   * ("Add a key" from the agents' choices, FR-607) saves it as it is. The agents' own choices are kept.
   */
  const addLlmConnection = (provider: LlmProviderOption['provider'] | null) => {
    saveWizardDraft(provider === null ? getValues() : { ...getValues(), llmProvider: provider, llmCredentialId: '', llmDefaultModel: '' }, step)
  }

  return { llmProviders, llmOptions, chooseLlmProvider, addLlmConnection }
}
