import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { toast } from 'sonner'

import { panelClass } from '../../components/shared/panel-class'
import { Alert, ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { fieldErrorSummary } from '../../components/ui/form-errors'
import { PageHeader } from '../../components/ui/states'
import { errorMessage, isApiError } from '../../lib/errors'
import { useNavigate } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { connectionKeys } from '../connections/connections-api'
import { PlatformGitAlert } from '../deployments/platform-git-alert'
import { suggestVercelProjectName } from '../deployments/vercel-project-rules'
import { GitHubErrorAlert } from '../github/github-error-alert'
import { useStackCatalog, useStackDetection } from '../stack/stack-api'
import { type StackFieldErrors, stackLayers } from '../stack/stack-composer'
import { detectedAnything, emptyStackSelection, selectionFromDetection, type StackSelection } from '../stack/stack-model'
import { useCreateProject } from './projects-api'
import { wizardDefaults, wizardSchema, type WizardValues } from './schemas'
import { useDeploymentWindows } from './use-deployment-windows'
import { useWizardLlm } from './use-wizard-llm'
import { useWizardRepository } from './use-wizard-repository'
import { handleCreateError } from './wizard-create-error'
import { WizardDeploymentStep } from './wizard-deployment-step'
import { clearWizardDraft, readWizardDraft } from './wizard-draft'
import { hostField, hostGroupLinkFieldOf, hostSecretFields } from './wizard-host-fields'
import { applyHostSetups, type HostSetupFailure } from './wizard-host-setup'
import { hostSlotsOfChoice, isHostChosen, wizardHosts } from './wizard-hosts'
import { WizardHostsStep } from './wizard-hosts-step'
import { WizardRepositoryStep } from './wizard-repository-step'
import { type Field, fieldIds, firstStepWithError, LAST_STEP, repoOwner, type Source, stepFields, stepIndex, stepKeys, stepTitle, suggestedHostName, toRequest } from './wizard-request'
import { HostSetupOutcome, ReviewSummary, StepIndicator } from './wizard-review'
import { detectionIdOf, detectRequestOf, stackSnapshot, type WizardStackField, wizardStackFieldList, wizardStackFields, wizardStackLayerFields } from './wizard-stack'
import { WizardStackStep } from './wizard-stack-step'
import { WizardConfigurationStep, WizardIdeaStep, WizardSourceStep, WizardVersionStep } from './wizard-steps'

/**
 * /build/new (FR-5, FR-66, FR-73, FR-74, FR-86, FR-88): eight steps with per-step validation; "Import an existing repository" asks
 * for the request, the repository with its released version, and the version to develop. Create navigates to the
 * new project.
 */
export function NewProjectWizard({ initialSource }: { initialSource?: Source } = {}) {
  const navigate = useNavigate()
  const create = useCreateProject()
  const queryClient = useQueryClient()
  /** §7: the project exists and its hosts are being set up; it can't be created again. */
  const [settingUpHosts, setSettingUpHosts] = useState(false)
  /** §7: what couldn't be set up after create; the project is usable and Settings → Deployment takes it from there. */
  const [hostOutcome, setHostOutcome] = useState<{ projectId: string; failures: HostSetupFailure[] } | null>(null)
  /**
   * FR-159: back from Connections ("Add a connection"), the wizard saved in session storage. The authenticated layout
   * renders pages only in the browser, so it is read on the first render (and removed once used).
   */
  const [draft] = useState(readWizardDraft)
  useEffect(() => {
    if (draft) {
      clearWizardDraft()
    }
  }, [draft])
  const [step, setStep] = useState(() => (draft ? Math.min(draft.step, LAST_STEP) : 0))
  /** The create failure, with the error itself so GitHub codes can offer their way out (install link, connect). */
  const [serverError, setServerError] = useState<{ message: string; error?: unknown } | null>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  /** False until the first step change, so the page heading (not the step heading) has focus on arrival. */
  const [moveFocus, setMoveFocus] = useState(false)

  const {
    register,
    handleSubmit,
    trigger,
    getValues,
    setValue,
    getFieldState,
    resetField,
    control,
    setError,
    formState: { errors },
  } = useForm<WizardValues>({
    resolver: zodResolver(wizardSchema),
    defaultValues: draft?.values ?? (initialSource ? { ...wizardDefaults, source: initialSource } : wizardDefaults),
    mode: 'onTouched',
  })

  /** FR-171: the tracker items picked on the Idea step. */
  const sourceImports = useWatch({ control, name: 'sourceImports' })

  /**
   * FR-207, FR-209: `?source=import` (Home's "Import a repository", the palette's "Import repository") chooses Import,
   * also when the wizard is already open (no remount); a saved draft (FR-159) wins.
   */
  const [seenSource, setSeenSource] = useState(initialSource)
  if (initialSource !== seenSource) {
    setSeenSource(initialSource)
    if (initialSource === 'import' && !draft) {
      setStep(0)
    }
  }
  useEffect(() => {
    if (initialSource === 'import' && !draft && getValues('source') !== 'import') {
      setValue('source', 'import')
    }
  }, [initialSource, draft, getValues, setValue])

  /** FR-114: the Stack step's sub-step (Frontend → Backend → Data → VCS → Deployment). */
  const [stackSubStep, setStackSubStep] = useState(0)

  // Focus the new step's heading so keyboard and screen-reader users start at the top of it.
  useEffect(() => {
    if (moveFocus) {
      headingRef.current?.focus()
    }
  }, [step, stackSubStep, moveFocus])

  const goTo = (next: number) => {
    setMoveFocus(true)
    setServerError(null)
    setStep(next)
  }

  const key = stepKeys[step] ?? 'source'
  const source = useWatch({ control, name: 'source' })
  const importing = source === 'import'
  const gitMode = useWatch({ control, name: 'gitMode' })
  const repoFullName = useWatch({ control, name: 'repoFullName' })
  const repoHasCode = useWatch({ control, name: 'repoHasCode' })
  const releasedTag = useWatch({ control, name: 'releasedTag' })
  const releasedVersion = useWatch({ control, name: 'releasedVersion' })
  const deploymentMode = useWatch({ control, name: 'deploymentMode' })
  const vercelProjectMode = useWatch({ control, name: 'vercelProjectMode' })
  const vercelConnectionId = useWatch({ control, name: 'vercelConnectionId' })
  const llmProvider = useWatch({ control, name: 'llmProvider' })
  const stackKind = useWatch({ control, name: 'stackKind' })
  const stackValues: readonly string[] = useWatch({ control, name: wizardStackFieldList })
  const stackSelection = Object.fromEntries(
    Object.keys(wizardStackFields).map((k, i) => [k, stackValues[i] ?? '']),
  ) as unknown as StackSelection
  // Watched so detection re-reads the repository fields (FR-118).
  useWatch({ control, name: ['repoUrl', 'localSourcePath', 'defaultBranch', 'gitToken'] })

  // FR-88, §7: suggest the new resources' names from the project name when the step opens.
  useEffect(() => {
    if (key !== 'deployment') {
      return
    }
    const suggested = suggestVercelProjectName(getValues('name'))
    if (!getValues('vercelProjectName')) {
      setValue('vercelProjectName', suggested)
    }
    for (const slot of ['Group', 'Frontend', 'Backend'] as const) {
      if (!getValues(hostField(slot, 'Name'))) {
        setValue(hostField(slot, 'Name'), suggestedHostName(getValues('name'), slot))
      }
    }
  }, [key, getValues, setValue])

  const repository = useWizardRepository({
    control,
    getValues,
    setValue,
    getFieldState,
    resetField,
    draft,
    gitMode,
    repoFullName,
    importing,
    releasedTag,
    releasedVersion,
    step,
  })
  const { refs, gitlabRefs, bitbucketRefs, saveDraftForConnections, setVersionEdited } = repository

  const { llmProviders, llmOptions, chooseLlmProvider, addLlmConnection } = useWizardLlm({ draft, getValues, setValue, step })

  // FR-114: the stack catalog (option cards) and the composition fields, set from the five sub-steps.
  const stackCatalog = useStackCatalog(step >= stepIndex('stack'))
  const [liveStackErrors, setLiveStackErrors] = useState<StackFieldErrors>({})
  const setStack = useCallback(
    (sel: StackSelection) => {
      for (const [k, field] of Object.entries(wizardStackFields) as [keyof StackSelection, WizardStackField][]) {
        if (getValues(field) !== sel[k]) {
          setValue(field, sel[k], { shouldDirty: true, shouldValidate: getFieldState(field).invalid })
          // FR-188: the windows follow the hosts; the Deployment step asks for them again.
          if (hostSlotsOfChoice[k]) {
            setValue('hostWindows', '')
            for (const link of Object.values(hostGroupLinkFieldOf)) {
              setValue(link, '')
            }
          }
          // §7: a new host starts its setup afresh: another platform's connection or resource means nothing to it.
          for (const slot of hostSlotsOfChoice[k] ?? []) {
            setValue(hostField(slot, 'Mode'), 'skip')
            setValue(hostField(slot, 'ConnectionId'), '')
            setValue(hostField(slot, 'ResourceId'), '')
            setValue(hostField(slot, 'ConnectionString'), '')
            setValue(hostField(slot, 'Region'), '')
            setValue(hostField(slot, 'Plan'), '')
            // Only the suggested name carries over; another is cleared, and the Deployment step suggests one again.
            if (getValues(hostField(slot, 'Name')) !== suggestedHostName(getValues('name'), slot)) {
              setValue(hostField(slot, 'Name'), '')
            }
          }
        }
      }
    },
    [getValues, setValue, getFieldState],
  )
  const stackErrors: StackFieldErrors = { ...liveStackErrors }
  for (const [k, field] of Object.entries(wizardStackFields) as [keyof StackSelection, WizardStackField][]) {
    const message = errors[field]?.message
    if (message) {
      stackErrors[k] = message
    }
  }

  // FR-178: an import of a repository with code can infer its stack (the default). Empty repositories and scratch
  // projects don't see the option. URL + token and Local imports have code unless the server says otherwise
  // (STACK_INFER_NO_CODE).
  const inferAvailable = importing && (gitMode === 'github_pat' || gitMode === 'local' || repoHasCode)
  const inferDefaulted = useRef(draft !== null)
  useEffect(() => {
    if (key !== 'stack') {
      return
    }
    if (!inferAvailable) {
      if (getValues('stackKind') === 'infer') {
        setValue('stackKind', 'general')
      }
      return
    }
    if (!inferDefaulted.current) {
      inferDefaulted.current = true
      if (!getFieldState('stackKind').isDirty) {
        setValue('stackKind', 'infer')
      }
    }
  }, [key, inferAvailable, getValues, setValue, getFieldState])

  // FR-118: an import pre-fills the Stack step from the repository's files (never blocking). Detection runs only while
  // the Stack step is shown, and a result is applied only while the stack is untouched since the last applied one, so
  // a late answer or a new repository never overwrites the user's own choices.
  const detectRequest = importing && key === 'stack' ? detectRequestOf(getValues()) : null
  const detection = useStackDetection(detectRequest)
  const detectionKey = detection.data && detectRequest ? detectionIdOf(detectRequest, detection.data) : null
  const appliedDetection = useWatch({ control, name: 'stackDetection' })
  const lastApplied = useRef<string | null>(null)
  useEffect(() => {
    if (key !== 'stack' || !detection.data || !detectionKey || getValues('stackDetection') === detectionKey) {
      return
    }
    const values = getValues()
    lastApplied.current ??= stackSnapshot(draft?.values ?? wizardDefaults)
    if (stackSnapshot(values) !== lastApplied.current) {
      return
    }
    const found = detectedAnything(detection.data)
    setStack(found ? selectionFromDetection(detection.data, emptyStackSelection) : emptyStackSelection)
    // FR-178: Infer (or Choose manually) stays the choice; detection pre-fills the layers (FR-118). Without one,
    // finding a stack switches to composing it.
    if (values.stackKind === 'general' && found) {
      setValue('stackKind', 'compose', { shouldDirty: true })
    }
    setValue('stackDetection', detectionKey)
    lastApplied.current = stackSnapshot(getValues())
  }, [key, detection.data, detectionKey, draft, getValues, setStack, setValue])

  const windows = useDeploymentWindows({ active: key === 'deployment' && stackKind === 'compose', selection: stackSelection, control, getValues, setValue })

  async function next() {
    if (key === 'stack' && getValues('stackKind') === 'compose') {
      const layers = stackLayers(stackCatalog.data)
      if (stackSubStep < layers.length - 1) {
        const fields = wizardStackLayerFields[layers[stackSubStep]?.id ?? ''] ?? []
        const valid = fields.length === 0 || (await trigger([...fields], { shouldFocus: true }))
        if (valid) {
          setMoveFocus(true)
          setServerError(null)
          setStackSubStep(stackSubStep + 1)
        }
        return
      }
    }
    const valid = await trigger(stepFields[key], { shouldFocus: true })
    if (valid) {
      // FR-178: with Infer, the Deployment step happens on the Analysis page.
      goTo(key === 'configuration' && getValues('stackKind') === 'infer' ? stepIndex('review') : step + 1)
    }
  }

  function back() {
    if (key === 'stack' && stackKind === 'compose' && stackSubStep > 0) {
      setMoveFocus(true)
      setStackSubStep(stackSubStep - 1)
      return
    }
    goTo(key === 'review' && stackKind === 'infer' ? stepIndex('configuration') : step - 1)
  }

  /** The sub-step of the first stack field with a server error (create's VALIDATION on `stack.*`). */
  const showStackField = (fields: readonly Field[]) => {
    const layers = stackLayers(stackCatalog.data)
    const index = layers.findIndex((l) => (wizardStackLayerFields[l.id] ?? []).some((f) => fields.includes(f)))
    if (index >= 0) {
      setStackSubStep(index)
    }
  }

  const failVersion = (field: 'developmentVersion' | 'releasedTag' | 'initialVersion', error: unknown) => {
    setError(field, { type: 'server', message: errorMessage(error, 'createProject') })
    goTo(stepIndex(field === 'releasedTag' ? 'repository' : 'version'))
  }

  /**
   * §7: the project exists; set up the hosts chosen in the Deployment step (a failure leaves a usable project), then go to
   * it, or stay and say what's left for Settings → Deployment.
   */
  const afterCreate = async (projectId: string, values: WizardValues) => {
    const toProject = () => navigate({ to: '/build/$projectId', params: { projectId } })
    const chosen = wizardHosts(values).filter((h) => isHostChosen(values, h.slot))
    if (chosen.length === 0) {
      await toProject()
      return
    }
    setSettingUpHosts(true)
    const failures = await applyHostSetups(projectId, values)
    for (const field of hostSecretFields) {
      setValue(field, '')
    }
    void queryClient.invalidateQueries({ queryKey: connectionKeys.platforms() })
    setSettingUpHosts(false)
    if (failures.length > 0) {
      setHostOutcome({ projectId, failures })
      return
    }
    toast.success('The build project is created and its hosts are being set up. Follow them in Settings → Deployment.')
    await toProject()
  }

  const submit = handleSubmit(
    (values) => {
      setServerError(null)
      create.mutate(toRequest(values), {
        onSuccess: (project) => {
          void afterCreate(project.id, values)
        },
        onError: (error) => {
          handleCreateError(error, values, {
            setError,
            goTo,
            setServerError,
            failVersion,
            showStackField,
            llmProviders,
            refs,
            gitlabRefs,
            bitbucketRefs,
          })
        },
      })
    },
    (invalid) => {
      goTo(firstStepWithError(invalid))
    },
  )

  const stepErrors = fieldErrorSummary(
    errors,
    Object.fromEntries(stepFields[key].map((f) => [f, fieldIds[f]])) as Partial<Record<Field, string>>,
  )
  const titles = stepKeys.map((k) => stepTitle(k, source, stackKind))

  if (hostOutcome) {
    return (
      <>
        <PageHeader title="New build project" />
        <HostSetupOutcome projectId={hostOutcome.projectId} failures={hostOutcome.failures} />
      </>
    )
  }

  return (
    <>
      <PageHeader title="New build project" />
      <StepIndicator current={step} titles={titles} />

      <form
        noValidate
        aria-labelledby="wizard-step-title"
        className={cn(panelClass, 'max-w-2xl p-4 sm:p-6')}
        onSubmit={(e) => {
          if (step < LAST_STEP) {
            e.preventDefault()
            void next()
          } else if (settingUpHosts) {
            // The project exists already.
            e.preventDefault()
          } else {
            void submit(e)
          }
        }}
      >
        <h2
          id="wizard-step-title"
          ref={headingRef}
          tabIndex={-1}
          className="mb-4 text-xl focus:outline-none"
        >
          Step {step + 1} of {stepKeys.length}: {titles[step]}
        </h2>

        <ErrorSummary title="Check this step" errors={stepErrors} />
        {serverError && (
          <div className="mb-4">
            {isApiError(serverError.error, 'PLATFORM_GIT_NOT_CONNECTED') ? (
              <PlatformGitAlert
                error={serverError.error}
                platform={serverError.error.platform ?? 'vercel'}
                message={serverError.message}
                title="We couldn't create the build project"
              />
            ) : isApiError(serverError.error, 'GITHUB_APP_NOT_INSTALLED') ||
              isApiError(serverError.error, 'GITHUB_NOT_CONNECTED') ? (
              <GitHubErrorAlert
                error={serverError.error}
                title="We couldn't create the build project"
                installTarget={repoOwner(getValues('repoFullName'))}
                returnUrl="/build/new"
              />
            ) : (
              <Alert tone="error" role="alert" title="We couldn't create the build project">
                <p>{serverError.message}</p>
              </Alert>
            )}
          </div>
        )}

        <div className="mt-2 flex flex-col gap-5">
          {key === 'source' && (
            <WizardSourceStep register={register} errors={errors} />
          )}

          {key === 'idea' && (
            <WizardIdeaStep
              register={register}
              errors={errors}
              importing={importing}
              sourceImports={sourceImports}
              setValue={setValue}
              getFieldState={getFieldState}
              trigger={trigger}
              saveDraftForConnections={saveDraftForConnections}
            />
          )}

          {key === 'repository' && (
            <WizardRepositoryStep
              register={register}
              errors={errors}
              repository={repository}
              importing={importing}
              source={source}
              gitMode={gitMode}
              repoFullName={repoFullName}
              repoHasCode={repoHasCode}
            />
          )}

          {key === 'version' && (
            <WizardVersionStep
              register={register}
              errors={errors}
              importing={importing}
              releasedVersion={releasedVersion}
              setVersionEdited={setVersionEdited}
              trigger={trigger}
            />
          )}

          {key === 'stack' && (
            <WizardStackStep
              register={register}
              errors={errors}
              inferAvailable={inferAvailable}
              stackKind={stackKind}
              importing={importing}
              detection={detection}
              gitMode={gitMode}
              stackCatalog={stackCatalog}
              stackSelection={stackSelection}
              setStack={setStack}
              stackSubStep={stackSubStep}
              setStackSubStep={setStackSubStep}
              detectionKey={detectionKey}
              appliedDetection={appliedDetection}
              stackErrors={stackErrors}
              setLiveStackErrors={setLiveStackErrors}
              windows={windows}
            />
          )}

          {key === 'configuration' && (
            <WizardConfigurationStep
              register={register}
              errors={errors}
              control={control}
              llmProviders={llmProviders}
              llmProvider={llmProvider}
              chooseLlmProvider={chooseLlmProvider}
              addLlmConnection={addLlmConnection}
            />
          )}

          {key === 'deployment' &&
            (stackKind === 'compose' ? (
              <WizardHostsStep
                hosts={wizardHosts({ stackKind, hostWindows: windows.hostWindows })}
                control={control}
                register={register}
                errors={errors}
                gitMode={gitMode}
                onAddConnection={saveDraftForConnections}
                caveats={windows.caveats}
                originNote={windows.originNote}
                separate={windows.separateParts}
                onToggleSeparate={windows.toggle}
                loading={windows.loading}
                loadError={windows.loadError}
                onRetry={windows.retry}
              />
            ) : (
              stackKind === 'infer' ? (
                <p className="text-sm text-muted-foreground">
                  The stack is inferred from the repository, so its hosts aren&apos;t known yet. Set up deployment on the
                  Analysis page once the stack is approved, or later in Settings → Deployment.
                </p>
              ) : (
                <WizardDeploymentStep register={register} errors={errors} values={{ gitMode, deploymentMode, vercelProjectMode, vercelConnectionId }} />
              )
            ))}

          {key === 'review' && <ReviewSummary values={getValues()} llmOptions={llmOptions} onEdit={goTo} />}
        </div>

        <div className="mt-6 flex flex-wrap justify-between gap-2">
          {step > 0 ? (
            <Button variant="secondary" onClick={back} disabled={settingUpHosts}>
              Back
            </Button>
          ) : (
            <span />
          )}
          {step < LAST_STEP ? (
            <Button type="submit" pending={windows.settling} pendingLabel="Checking the windows…">
              Next
            </Button>
          ) : (
            <Button type="submit" pending={create.isPending || settingUpHosts} pendingLabel={settingUpHosts ? 'Setting up the hosts…' : 'Creating…'}>
              Create build project
            </Button>
          )}
        </div>
      </form>
    </>
  )
}
