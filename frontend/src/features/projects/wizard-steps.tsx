import type { Dispatch, SetStateAction } from 'react'
import type { Control, FieldErrors, UseFormGetFieldState, UseFormRegister, UseFormSetValue, UseFormTrigger } from 'react-hook-form'

import { RadioGroup } from '../../components/ui/radio-group'
import { TextField } from '../../components/ui/text-field'
import { TextAreaField } from '../../components/ui/textarea-field'
import type { LlmProviderOption, useLlmProviders } from '../connections/connections-api'
import { TrackerImportField } from '../trackers/tracker-import-field'
import { parsePicks, serializePicks } from '../trackers/tracker-picks'
import { approvalModeDescriptions, approvalModeLabels, approvalModes } from './labels'
import { BUILD_FIX_HINT, limits, type WizardValues } from './schemas'
import { WizardLlmSection } from './wizard-llm-section'
import { fieldIds, sourceLabels } from './wizard-request'

/** FR-436: the wizard's Source, Idea, Version and Configuration steps (SPEC §7). */

export function WizardSourceStep({ register, errors }: {
  register: UseFormRegister<WizardValues>
  errors: FieldErrors<WizardValues>
}) {
  return (
    <RadioGroup
      id={fieldIds.source}
      legend="Where does the code come from?"
      inputProps={register('source')}
      error={errors.source?.message}
      options={[
        {
          value: 'scratch',
          label: sourceLabels.scratch,
          description: 'A new build project: the agents build the first version from your idea.',
        },
        {
          value: 'import',
          label: sourceLabels.import,
          description:
            'A repository that already has code: the Repository Analyst summarises it, then the agents develop the next version from your request.',
        },
      ]}
    />
  )
}

export function WizardIdeaStep({
  register,
  errors,
  importing,
  sourceImports,
  setValue,
  getFieldState,
  trigger,
  saveDraftForConnections,
}: {
  register: UseFormRegister<WizardValues>
  errors: FieldErrors<WizardValues>
  importing: boolean
  sourceImports: string
  setValue: UseFormSetValue<WizardValues>
  getFieldState: UseFormGetFieldState<WizardValues>
  trigger: UseFormTrigger<WizardValues>
  saveDraftForConnections: () => void
}) {
  return (
    <>
      <TextField
        id={fieldIds.name}
        label="Project name"
        maxLength={limits.nameMax}
        autoComplete="off"
        error={errors.name?.message}
        {...register('name')}
      />
      {importing ? (
        <TextAreaField
          id={fieldIds.idea}
          label="What should this version deliver?"
          hint="New features, improvements or fixes. The refinement agent reads the existing code's summary and asks how the change fits it."
          rows={8}
          maxLength={limits.ideaMax}
          error={errors.idea?.message}
          {...register('idea')}
        />
      ) : (
        <TextAreaField
          id={fieldIds.idea}
          label="Your idea"
          hint="What should the software do, and for whom? The refinement agent will ask follow-up questions."
          rows={8}
          maxLength={limits.ideaMax}
          error={errors.idea?.message}
          {...register('idea')}
        />
      )}
      <TrackerImportField
        picks={parsePicks(sourceImports)}
        onChange={(next) => {
          setValue('sourceImports', serializePicks(next), { shouldDirty: true })
          if (getFieldState('idea').error) {
            void trigger('idea')
          }
        }}
        onOpenConnections={saveDraftForConnections}
      />
    </>
  )
}

export function WizardVersionStep({
  register,
  errors,
  importing,
  releasedVersion,
  setVersionEdited,
  trigger,
}: {
  register: UseFormRegister<WizardValues>
  errors: FieldErrors<WizardValues>
  importing: boolean
  releasedVersion: string
  setVersionEdited: Dispatch<SetStateAction<boolean>>
  trigger: UseFormTrigger<WizardValues>
}) {
  return importing ? (
    <TextField
      id={fieldIds.developmentVersion}
      label="Version to develop"
      hint={
        releasedVersion
          ? `Greater than the released version ${releasedVersion}. Prefilled with its next minor; its release is tagged with it.`
          : 'The repository was never released, so this becomes its first release (semantic version, e.g. 0.1.0 or 1.0.0).'
      }
      autoComplete="off"
      spellCheck={false}
      maxLength={72}
      error={errors.developmentVersion?.message}
      {...register('developmentVersion', {
        onChange: () => {
          setVersionEdited(true)
          void trigger('developmentVersion')
        },
      })}
    />
  ) : (
    <TextField
      id={fieldIds.initialVersion}
      label="Initial version"
      hint="The first release version (semantic version, e.g. 0.1.0 or 1.0.0). The first release is tagged with it."
      autoComplete="off"
      spellCheck={false}
      maxLength={72}
      error={errors.initialVersion?.message}
      {...register('initialVersion')}
    />
  )
}

export function WizardConfigurationStep({
  register,
  errors,
  control,
  llmProviders,
  llmProvider,
  chooseLlmProvider,
  addLlmConnection,
}: {
  register: UseFormRegister<WizardValues>
  errors: FieldErrors<WizardValues>
  control: Control<WizardValues>
  llmProviders: ReturnType<typeof useLlmProviders>
  llmProvider: WizardValues['llmProvider']
  chooseLlmProvider: (option: LlmProviderOption) => void
  addLlmConnection: (provider: LlmProviderOption['provider'] | null) => void
}) {
  return (
    <>
      <RadioGroup
        id={fieldIds.approvalMode}
        legend="Approval mode"
        inputProps={register('approvalMode')}
        error={errors.approvalMode?.message}
        options={approvalModes.map((m) => ({
          value: m,
          label: approvalModeLabels[m],
          description: approvalModeDescriptions[m],
        }))}
      />
      <TextField
        id={fieldIds.complianceThreshold}
        label="Compliance threshold"
        hint="The review score (0.50–1.00) a release needs. Default 0.90."
        type="number"
        inputMode="decimal"
        min={limits.thresholdMin}
        max={limits.thresholdMax}
        step={0.01}
        error={errors.complianceThreshold?.message}
        {...register('complianceThreshold')}
      />
      <div className="grid gap-5 sm:grid-cols-2">
        <TextField
          id={fieldIds.maxFilesPerStep}
          label="Max files per step"
          hint="1–100. Default 20."
          type="number"
          inputMode="numeric"
          min={limits.filesMin}
          max={limits.filesMax}
          step={1}
          error={errors.maxFilesPerStep?.message}
          {...register('maxFilesPerStep')}
        />
        <TextField
          id={fieldIds.maxReviewCycles}
          label="Max review cycles"
          hint="1–10. Default 3."
          type="number"
          inputMode="numeric"
          min={limits.cyclesMin}
          max={limits.cyclesMax}
          step={1}
          error={errors.maxReviewCycles?.message}
          {...register('maxReviewCycles')}
        />
        <TextField
          id={fieldIds.maxBuildFixAttempts}
          label="Build fix attempts"
          hint={`0–10. Default 5. ${BUILD_FIX_HINT}.`}
          type="number"
          inputMode="numeric"
          min={limits.buildFixMin}
          max={limits.buildFixMax}
          step={1}
          error={errors.maxBuildFixAttempts?.message}
          {...register('maxBuildFixAttempts')}
        />
      </div>
      <TextField
        id={fieldIds.tokenBudget}
        label="Token budget (optional)"
        hint="At least 1,000 tokens. Leave empty for no limit."
        type="number"
        inputMode="numeric"
        min={limits.budgetMin}
        step={1}
        error={errors.tokenBudget?.message}
        {...register('tokenBudget')}
      />
      <WizardLlmSection
        providers={llmProviders}
        control={control}
        register={register}
        errors={errors}
        provider={llmProvider}
        onChooseProvider={chooseLlmProvider}
        onAddConnection={addLlmConnection}
      />
    </>
  )
}
