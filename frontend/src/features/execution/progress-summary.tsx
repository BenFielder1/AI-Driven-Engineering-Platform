import type { MouseEvent, ReactNode } from 'react'
import { flushSync } from 'react-dom'

import { panelClass } from '../../components/shared/panel-class'
import { StatusWord } from '../../components/shared/status-badge'
import { executionStatus } from '../../lib/status'
import { cn } from '../../lib/utils'
import type { ProjectState } from '../projects/projects-api'
import { RelativeTime } from '../projects/relative-time'
import type { ExecutionRunStatus, ExecutionStep } from './execution-api'
import { attemptText, stepAnchor } from './execution-steps'
import { waitText } from './step-wait'

function Stat({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="flex flex-col">
      <dt className="text-xs text-muted-foreground">{term}</dt>
      <dd className="font-mono text-lg font-medium tabular-nums">{children}</dd>
    </div>
  )
}

/** "step 2", "steps 2 and 3", "steps 2, 3 and 4". */
function stepList(steps: readonly ExecutionStep[]): string {
  const numbers = steps.map((s) => String(s.number))
  const last = numbers.pop() ?? ''
  return numbers.length === 0 ? `step ${last}` : `steps ${numbers.join(', ')} and ${last}`
}

/** What execution is doing, in words (FR-31, FR-37, FR-638); null when the status word says it all. */
function progressText(status: ExecutionRunStatus, running: readonly ExecutionStep[], steps: readonly ExecutionStep[]): string | null {
  const [first] = running
  if (!first) {
    if (status === 'paused') {
      return 'Paused: no new step starts until execution is resumed.'
    }
    if (status !== 'running') {
      return null
    }
    const rateLimit = steps.find((s) => s.waits?.kind === 'rate_limit')?.waits
    return rateLimit ? waitText(rateLimit) : 'Waiting for the next step to start…'
  }
  if (status === 'paused') {
    return running.length === 1
      ? `Pausing: step ${String(first.number)} (${first.title}) finishes, then no new step starts until execution is resumed.`
      : `Pausing: ${stepList(running)} finish, then no new step starts until execution is resumed.`
  }
  const text = running.length === 1 ? `Running step ${String(first.number)}: ${first.title}` : `Running ${stepList(running)}`
  // §4.137: a blocked step lets the running ones finish.
  const blocked = steps.filter((s) => s.status === 'blocked')
  return blocked.length === 0 ? text : `${text}. No new step starts, because ${stepList(blocked)} ${blocked.length === 1 ? 'is' : 'are'} blocked.`
}

/** FR-638: with several steps running, all of them in one place, each linked to its details further down. */
function RunningSteps({ steps, onShowSteps }: { steps: readonly ExecutionStep[]; onShowSteps: () => void }) {
  // The target must exist before the browser follows the link, and its run may be collapsed.
  const follow = (event: MouseEvent, step: ExecutionStep) => {
    if (event.metaKey || event.ctrlKey || event.shiftKey) {
      return
    }
    flushSync(onShowSteps)
    document.getElementById(stepAnchor(step))?.focus({ preventScroll: true })
  }
  return (
    <ul aria-label="Running steps" className="flex flex-col divide-y divide-border/60 border-y border-border/60">
      {steps.map((step) => (
        <li key={step.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 py-2 text-sm">
          <a
            href={`#${stepAnchor(step)}`}
            onClick={(event) => {
              follow(event, step)
            }}
            className="min-h-6 min-w-0 font-medium break-words text-primary underline"
          >
            Step {step.number}: {step.title}
          </a>
          <span className="text-muted-foreground">{attemptText(step)}</span>
          {step.startedAt && (
            <span className="text-muted-foreground">
              Started <RelativeTime iso={step.startedAt} />
            </span>
          )}
        </li>
      ))}
    </ul>
  )
}

/** Progress summary (FR-31, FR-33, FR-37, FR-638): status, the running steps and counts over the current plan's steps. */
export function ProgressSummary({
  status,
  state,
  steps,
  running,
  onShowSteps,
  canAct,
}: {
  status: ExecutionRunStatus
  state: ProjectState
  /** The current plan's steps, and those of them that run now (lowest number first). */
  steps: readonly ExecutionStep[]
  running: readonly ExecutionStep[]
  /** Opens the run that has the steps. */
  onShowSteps: () => void
  /** FR-565: the viewer decides the blocked step's escalation gate (Owners), so Blocked reads "Waiting for you". */
  canAct: boolean
}) {
  const c = state.execution
  const text = progressText(status, running, steps)
  return (
    <section aria-labelledby="execution-progress" className={cn(panelClass, 'flex flex-col gap-3 p-4')}>
      <div className="flex flex-wrap items-center gap-2">
        <h3 id="execution-progress" className="text-lg">
          Progress
        </h3>
        <StatusWord status={executionStatus(status, canAct)} />
      </div>
      {/* One sentence, read whole and only when it changes. The list below stays outside: its times keep changing. */}
      <div aria-live="polite" aria-atomic="true" className="text-sm">
        {text && (
          <p>
            {status === 'running' && running.length === 0 && (
              <span aria-hidden="true" className="mr-2 inline-block size-3 motion-safe:animate-pulse rounded-full bg-primary align-middle" />
            )}
            {text}
          </p>
        )}
      </div>
      {running.length > 1 && <RunningSteps steps={running} onShowSteps={onShowSteps} />}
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
