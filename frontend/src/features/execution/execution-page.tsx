import { useState, type ReactNode } from 'react'
import { toast } from 'sonner'

import { Alert } from '../../components/ui/alert'
import { isLlmRefusal, LlmRefusal } from '../../components/shared/llm-refusal'
import { StatusWord } from '../../components/shared/status-badge'
import { Button } from '../../components/ui/button'
import { EmptyState, ErrorState, LoadingState } from '../../components/ui/states'
import { errorMessage, errorReasons } from '../../lib/errors'
import { useDocumentTitle } from '../../lib/use-document-title'
import { PullRequestSection } from '../git/pull-request-section'
import { StageGates } from '../stages/stage-gates'
import { StageHeader } from '../stages/stage-header'
import { stageGates } from '../stages/stage-model'
import { StageRuns } from '../stages/stage-runs'
import { useGates } from '../gates/gates-api'
import type { ArtifactType } from '../artifacts/artifacts-api'
import { phaseLabels } from '../projects/labels'
import { executionStatus } from '../../lib/status'
import { useProjectAccess } from '../projects/project-context'
import { useProjectState, type ProjectState } from '../projects/projects-api'
import {
  useExecutionControl,
  useExecutionRuns,
  useExecutionSteps,
  type ExecutionAction,
  type ExecutionRunStatus,
  type ExecutionStep,
} from './execution-api'
import { BuildCheckPanel } from './build-check-panel'
import { ExecutionRuns, RunsState, StepRunExtras } from './execution-runs'
import { ExecutionStepItem } from './execution-steps'
import { panelClass } from '../../components/shared/panel-class'
import { cn } from '../../lib/utils'

const actionLabels: Record<ExecutionAction, { label: string; pending: string }> = {
  start: { label: 'Start execution', pending: 'Starting…' },
  pause: { label: 'Pause execution', pending: 'Pausing…' },
  resume: { label: 'Resume execution', pending: 'Resuming…' },
}

/** SPEC 7.1: the async result of a control call, as a toast. */
const controlToasts: Record<ExecutionAction, string> = {
  start: 'Execution started.',
  pause: 'Execution will pause after the current step.',
  resume: 'Execution resumed.',
}

interface Control {
  action: ExecutionAction
  /** Why the button is disabled; `null` when it can be used. */
  disabledReason: string | null
}

/**
 * FR-31, FR-33: steps a start can run: pending ones, rejected ones (retried first) and an interrupted `in_progress`
 * step (the next start continues it).
 */
function runnableSteps(state: ProjectState): number {
  const c = state.execution
  return c.pending + c.rejected + c.inProgress
}

/**
 * The current plan, as the backend defines it: the most recently created locked plan. An approved implementation
 * plan invalidates the optimisation plan (§4.4), so a locked optimisation plan is always the newer one.
 */
function currentPlanType(state: ProjectState): ArtifactType {
  const optimisation = state.artifacts.find((a) => a.type === 'optimization_plan')
  return (optimisation?.currentLockedVersion ?? null) !== null ? 'optimization_plan' : 'implementation_plan'
}

/** FR-31, FR-37: which control the status offers, and why it can't be used right now (if so). */
function controlFor(status: ExecutionRunStatus, state: ProjectState, hasPlan: boolean): Control | null {
  const outOfPhase =
    state.phase === 'execution'
      ? null
      : `Execution runs only in the Execution phase; the project is in ${phaseLabels[state.phase]}.`
  switch (status) {
    case 'completed':
      return null
    case 'paused':
      return { action: 'resume', disabledReason: outOfPhase }
    case 'running':
      return { action: 'pause', disabledReason: outOfPhase }
    case 'blocked':
      return {
        action: 'start',
        disabledReason: 'A step is blocked. Execution continues once an Owner decides its escalation gate.',
      }
    case 'idle':
      return {
        action: 'start',
        disabledReason:
          outOfPhase ??
          (!hasPlan
            ? 'There are no steps yet: they are created when the implementation plan is approved.'
            : runnableSteps(state) === 0
              ? 'Nothing is left to run: no step is pending, rejected (waiting for a retry) or interrupted.'
              : null),
      }
  }
}

function Stat({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="flex flex-col">
      <dt className="text-xs text-muted-foreground">{term}</dt>
      <dd className="font-mono text-lg font-medium tabular-nums">{children}</dd>
    </div>
  )
}

/** Progress summary (FR-31, FR-33, FR-37): status, current step and counts over the current plan's steps. */
function ProgressSummary({
  status,
  state,
  current,
  canAct,
}: {
  status: ExecutionRunStatus
  state: ProjectState
  current: ExecutionStep | undefined
  /** FR-565: the viewer decides the blocked step's escalation gate (Owners), so Blocked reads "Waiting for you". */
  canAct: boolean
}) {
  const c = state.execution
  return (
    <section aria-labelledby="execution-progress" className={cn(panelClass, 'flex flex-col gap-3 p-4')}>
      <div className="flex flex-wrap items-center gap-2">
        <h3 id="execution-progress" className="text-lg">
          Progress
        </h3>
        <StatusWord status={executionStatus(status, canAct)} />
      </div>
      <div aria-live="polite" className="text-sm">
        {current && status === 'paused' ? (
          <p>
            Pausing: step {current.number} ({current.title}) finishes, then no new step starts until execution is resumed.
          </p>
        ) : current ? (
          <p>
            Running step {current.number}: {current.title}
          </p>
        ) : status === 'running' ? (
          <p role="status" aria-busy="true">
            <span aria-hidden="true" className="mr-2 inline-block size-3 motion-safe:animate-pulse rounded-full bg-primary align-middle" />
            Waiting for the next step to start…
          </p>
        ) : status === 'paused' ? (
          <p>Paused: no new step starts until execution is resumed.</p>
        ) : null}
      </div>
      {c.total > 0 && (
        <>
          <label className="flex flex-col gap-1 text-sm">
            <span>
              {c.completed} of {c.total} steps completed
            </span>
            <progress value={c.completed} max={c.total} className="h-2 w-full" />
          </label>
          <dl className="grid grid-cols-3 gap-3 sm:grid-cols-6">
            <Stat term="Total">{c.total}</Stat>
            <Stat term="Pending">{c.pending}</Stat>
            <Stat term="In progress">{c.inProgress}</Stat>
            <Stat term="Completed">{c.completed}</Stat>
            <Stat term="Rejected">{c.rejected}</Stat>
            <Stat term="Blocked">{c.blocked}</Stat>
          </dl>
        </>
      )}
    </section>
  )
}

/**
 * /build/:id/execution (SPEC §7; FR-31–FR-34, FR-37): progress summary, start/pause/resume for writers, and the
 * current plan's steps with status, attempt, Guardian violations, commit and file manifest, and once every step
 * completed the pull request or branch comparison (FR-36), then the build check timeline before review (FR-259,
 * D-0.6.1-23). Live `step` events
 * refresh the steps, /state and the PR (FR-46); `buildCheckUpdated` updates the build check.
 */
export function ExecutionPage() {
  const { project, can, readOnly, releaseVersionId } = useProjectAccess()
  useDocumentTitle(`Execution · ${project.name}`)
  const state = useProjectState(project.id)
  // The counts and runner status in /state cover the current plan, so the list shows that plan's steps too. A past
  // release version (FR-62) shows its implementation plan's steps, read-only.
  const planType = readOnly ? 'implementation_plan' : state.data ? currentPlanType(state.data) : 'implementation_plan'
  const steps = useExecutionSteps(project.id, planType, null, state.data !== undefined, releaseVersionId)
  const runs = useExecutionRuns(project.id, releaseVersionId)
  const gates = useGates(project.id)
  const writer = can('startExecution')
  const control = useExecutionControl(project.id)
  const [controlError, setControlError] = useState<unknown>(null)
  const [failedAction, setFailedAction] = useState<ExecutionAction>('start')

  const header = (
    <StageHeader
      stage="execution"
      awaitingApproval={state.data?.pendingGates.some((g) => g.type === 'escalation') ?? false}
    />
  )

  if (state.isPending || steps.isPending) {
    return (
      <section aria-labelledby="execution-title">
        {header}
        <LoadingState label="Loading execution…" />
      </section>
    )
  }
  if (state.isError || steps.isError) {
    return (
      <section aria-labelledby="execution-title">
        {header}
        <ErrorState
          error={state.error ?? steps.error}
          title="Execution couldn't load"
          onRetry={() => {
            void state.refetch()
            void steps.refetch()
          }}
        />
      </section>
    )
  }

  const s = state.data
  const { plan } = steps.data
  const list = steps.data.steps
  // FR-31: the runner's status comes from /state (the 202 of a control call is written into it straight away).
  const status = s.executionStatus
  const current = list.find((x) => x.status === 'in_progress')
  // FR-33: a blocked step links to its own pending escalation gate.
  const escalationGateFor = (step: ExecutionStep) =>
    gates.data?.find((g) => g.type === 'escalation' && g.status === 'pending' && g.executionStepId === step.id) ?? null
  const ctl = controlFor(status, s, plan !== null && list.length > 0)

  const run = (action: ExecutionAction) => {
    setControlError(null)
    control.mutate(action, {
      onSuccess: () => {
        toast.success(controlToasts[action])
      },
      onError: (error) => {
        setControlError(error)
        setFailedAction(action)
      },
    })
  }

  const reasons = controlError ? errorReasons(controlError) : []
  const summaries = new Map((runs.data ?? []).flatMap((r) => r.steps).map((x) => [x.id, x] as const))
  const activeSteps =
    plan !== null && list.length > 0 ? (
      <ol aria-label="Execution steps" className="flex flex-col gap-3">
        {list.map((step) => {
          const summary = summaries.get(step.id)
          return (
            <ExecutionStepItem
              key={step.id}
              projectId={project.id}
              step={step}
              current={step.id === current?.id}
              escalationGate={step.status === 'blocked' ? escalationGateFor(step) : null}
              extra={summary ? <StepRunExtras step={summary} /> : undefined}
            />
          )
        })}
      </ol>
    ) : null

  // D-0.6.1-23: the build check's fix cards show their steps' live status, from the steps on the page (the current plan's
  // steps first, then the runs' step summaries); live `step` events refresh both.
  const fixStepCandidates = [...list, ...(runs.data ?? []).flatMap((r) => r.steps)].filter((x) => x.origin === 'build_fix')

  const activeRunId = readOnly ? null : (plan?.artifactId ?? null)
  const activeInRuns = activeRunId !== null && (runs.data ?? []).some((r) => r.id === activeRunId && !r.superseded)

  return (
    <section aria-labelledby="execution-title">
      {header}
      <div className="flex flex-col gap-5">
        {writer && ctl && (
          <div className="flex flex-col gap-2">
            <div>
              <Button
                variant={ctl.action === 'pause' ? 'secondary' : 'primary'}
                disabled={ctl.disabledReason !== null}
                aria-describedby={ctl.disabledReason ? 'execution-control-reason' : undefined}
                pending={control.isPending}
                pendingLabel={actionLabels[ctl.action].pending}
                onClick={() => {
                  run(ctl.action)
                }}
              >
                {actionLabels[ctl.action].label}
              </Button>
            </div>
            {ctl.disabledReason && (
              <p id="execution-control-reason" className="text-sm text-muted-foreground">
                {ctl.disabledReason}
              </p>
            )}
          </div>
        )}
        {!writer && !readOnly && (
          <Alert tone="info">You can follow execution here. Only Contributors and Owners can start, pause or resume it.</Alert>
        )}
        <div role="alert" aria-live="assertive">
          {controlError !== null && !isLlmRefusal(controlError) && (
            <Alert tone="error" title={errorMessage(controlError, 'executionControl')}>
              {reasons.length > 0 && (
                <ul className="mt-1 list-disc pl-5">
                  {reasons.map((r) => (
                    <li key={r}>{r}</li>
                  ))}
                </ul>
              )}
            </Alert>
          )}
        </div>
        <LlmRefusal error={controlError} project={{ id: project.id, kind: 'build' }} title={`We couldn't ${failedAction} execution`} />

        {!readOnly && <ProgressSummary status={status} state={s} current={current} canAct={can('decideGates')} />}

        {!readOnly && <PullRequestSection projectId={project.id} state={s} writer={writer} />}

        {/* FR-259: the build check of the current review cycle while in Execution (else the newest), above the steps. */}
        <BuildCheckPanel
          projectId={project.id}
          versionId={readOnly ? (releaseVersionId ?? null) : s.releaseVersionId}
          cycle={!readOnly && s.phase === 'execution' ? s.review.cycle : null}
          maxAttempts={project.maxBuildFixAttempts}
          steps={fixStepCandidates}
        />

        {/* The live steps of the current plan always show, even before the runs list has caught up with it. */}
        {!readOnly && activeSteps && !activeInRuns && (
          <section aria-labelledby="execution-active-steps" className="flex flex-col gap-3">
            <h3 id="execution-active-steps" className="text-lg">
              Current run
            </h3>
            {activeSteps}
          </section>
        )}
        {runs.isPending || runs.isError ? (
          <RunsState isPending={runs.isPending} error={runs.error} onRetry={() => void runs.refetch()} />
        ) : runs.data.length === 0 ? (
          !readOnly && activeSteps ? null : (
            <EmptyState title="No execution steps yet">
              <p>Steps are created from the implementation plan when it&apos;s approved.</p>
            </EmptyState>
          )
        ) : (
          <ExecutionRuns
            runs={runs.data}
            activeRunId={activeInRuns ? activeRunId : null}
            activeSteps={activeInRuns ? activeSteps : null}
          />
        )}

        <StageGates types={stageGates.execution} filter={(g) => g.stepNumber !== null} />
        <StageRuns agent="code_generator" />
      </div>
    </section>
  )
}
