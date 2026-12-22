import type { FieldErrors, UseFormRegister } from 'react-hook-form'

import { Alert } from '../../components/ui/alert'
import { RadioGroup } from '../../components/ui/radio-group'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { errorMessage } from '../../lib/errors'
import type { useStackCatalog, useStackDetection } from '../stack/stack-api'
import { StackComposer, type StackFieldErrors } from '../stack/stack-composer'
import { detectedAnything, type StackSelection } from '../stack/stack-model'
import { StackSummary } from '../stack/stack-summary'
import type { WizardValues } from './schemas'
import type { useDeploymentWindows } from './use-deployment-windows'
import { fieldIds } from './wizard-request'
import { repoHostLabelOf, repoVcsOf, WIZARD_STACK_PREFIX } from './wizard-stack'

/** FR-436: the wizard's Stack step (FR-114, FR-118, FR-178, FR-641). */
export function WizardStackStep({
  register,
  errors,
  hasCode,
  stackKind,
  importing,
  detection,
  gitMode,
  stackCatalog,
  stackSelection,
  setStack,
  stackSubStep,
  setStackSubStep,
  detectionKey,
  appliedDetection,
  stackErrors,
  setLiveStackErrors,
  windows,
}: {
  register: UseFormRegister<WizardValues>
  errors: FieldErrors<WizardValues>
  /** FR-178, FR-641: a repository with code is inferred; one without gets a recommendation. */
  hasCode: boolean
  stackKind: WizardValues['stackKind']
  importing: boolean
  detection: ReturnType<typeof useStackDetection>
  gitMode: WizardValues['gitMode']
  stackCatalog: ReturnType<typeof useStackCatalog>
  stackSelection: StackSelection
  setStack: (sel: StackSelection) => void
  stackSubStep: number
  setStackSubStep: (subStep: number) => void
  detectionKey: string | null
  appliedDetection: string
  stackErrors: StackFieldErrors
  setLiveStackErrors: (errors: StackFieldErrors) => void
  windows: { separateParts: ReturnType<typeof useDeploymentWindows>['separateParts'] }
}) {
  return (
    <>
      <RadioGroup
        id={fieldIds.stackKind}
        legend="How should the agents build it?"
        inputProps={register('stackKind')}
        error={errors.stackKind?.message}
        options={[
          hasCode
            ? {
                value: 'infer',
                label: 'Infer from the repository (recommended)',
                description:
                  'The Stack Analyst reads the code and proposes each layer, with its evidence. You review it, fill any blanks and choose the hosts on the Analysis page.',
              }
            : {
                value: 'recommend',
                label: 'Recommend a stack (recommended)',
                description:
                  'The Stack Advisor reads your idea and picks each layer, with its reasons and the connections it needs. You agree it, or change it, on the Analysis page.',
              },
          {
            value: 'compose',
            label: importing && hasCode ? 'Choose manually' : 'Choose the stack',
            description:
              importing && hasCode
                ? 'Pick the frontend, backend, data, version control and deployment layers yourself, pre-filled from the repository.'
                : 'Pick the frontend, backend, data, version control and deployment layers. A specialist agent works on each layer.',
          },
        ]}
      />
      {stackKind === 'infer' && (
        <Alert tone="info" title="The stack is inferred after the project is created">
          <p>
            The layer choices and the Deployment step are skipped here. Once the project exists, the Stack Analyst
            reads the repository. On the Analysis page you review its findings, answer anything it couldn&apos;t
            decide, choose the hosts and set up deployment. The version control layer comes from the repository.
          </p>
        </Alert>
      )}
      {stackKind === 'recommend' && (
        <Alert tone="info" title="What happens next">
          <p>
            The layer choices and the Deployment step are skipped here. The project opens on the Analysis page, where the
            Stack Advisor recommends a stack for your idea. It prefers platforms you&apos;ve already connected. You can
            change any layer and add a missing connection. Refinement starts after you approve the stack.
          </p>
        </Alert>
      )}
      {importing && stackKind === 'compose' && <DetectionNotice detection={detection} gitMode={gitMode} />}
      {stackKind === 'compose' &&
        (stackCatalog.isPending ? (
          <LoadingState label="Loading the stack catalog…" />
        ) : stackCatalog.isError ? (
          <ErrorState
            error={stackCatalog.error}
            title="The stack catalog couldn't load"
            onRetry={() => void stackCatalog.refetch()}
          />
        ) : (
          <>
            <StackComposer
              catalog={stackCatalog.data}
              value={stackSelection}
              onChange={setStack}
              subStep={stackSubStep}
              onSubStepChange={setStackSubStep}
              idPrefix={WIZARD_STACK_PREFIX}
              vcsFixed={repoVcsOf(gitMode)}
              vcsFixedReason={`Set from the repository you chose (${repoHostLabelOf(gitMode) ?? 'GitHub'}). It can only be the repository's host.`}
              detection={importing && detectionKey !== null && detectionKey === appliedDetection ? detection.data : null}
              errors={stackErrors}
              separateParts={windows.separateParts}
            />
            <StackSummary catalog={stackCatalog.data} value={stackSelection} onFieldErrors={setLiveStackErrors} separateParts={windows.separateParts} />
          </>
        ))}
    </>
  )
}

/** FR-118: what import detection found (or that it couldn't run); it never blocks the step. */
export function DetectionNotice({
  detection,
  gitMode,
}: {
  detection: ReturnType<typeof useStackDetection>
  gitMode: WizardValues['gitMode']
}) {
  if (detection.isPending && detection.fetchStatus === 'idle') {
    return null
  }
  if (detection.isPending) {
    return (
      <p role="status" className="text-sm text-muted-foreground">
        Detecting the repository&apos;s stack…
      </p>
    )
  }
  if (detection.isError) {
    return (
      <Alert tone="info" role="status" title="We couldn't detect the stack">
        <p>
          {errorMessage(
            detection.error,
            gitMode === 'gitlab' ? 'detectStackGitLab' : gitMode === 'bitbucket' ? 'detectStackBitbucket' : 'detectStack',
          )}
        </p>
      </Alert>
    )
  }
  const d = detection.data
  if (!detectedAnything(d)) {
    return (
      <p role="status" className="text-sm text-muted-foreground">
        Nothing was detected in the repository, so no layer is pre-filled.
      </p>
    )
  }
  return (
    <Alert tone="success" role="status" title="Stack detected">
      <p>
        The layers detected in <code className="font-mono">{d.ref}</code> are pre-filled and marked Detected. You can
        change any of them.
      </p>
      {d.truncated && <p className="mt-1">The repository has more files than Tevrin listed, so some layers may be missing.</p>}
    </Alert>
  )
}
