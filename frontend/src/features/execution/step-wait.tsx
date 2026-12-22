import { Clock, RotateCcw } from 'lucide-react'

import type { ExecutionStep, StepWait, StepWaitKind } from './execution-api'

/** What ends the wait, where the reason alone doesn't say. */
const whatNext: Record<StepWaitKind, string | null> = {
  dependencies: null,
  blocked_step: 'New steps start once an Owner decides its escalation gate.',
  rate_limit: 'New steps start again when it passes.',
  clash: null,
  limit: null,
  disk_space: null,
  on_hold: null,
}

/** A kind this version doesn't know still shows its reason (the API can be newer than the page). */
const isKnownKind = (kind: string): kind is StepWaitKind => Object.hasOwn(whatNext, kind)

/** "step 2", "steps 2 and 3", "steps 2, 3 and 4". */
export function stepList(numbers: readonly number[]): string {
  const last = String(numbers.at(-1) ?? '')
  return numbers.length > 1 ? `steps ${numbers.slice(0, -1).join(', ')} and ${last}` : `step ${last}`
}

/** The API's reason for a hold says to start execution; while it is also paused, the button there is Resume. */
const reasonOf = (waits: StepWait, paused: boolean): string =>
  waits.kind === 'on_hold' && paused
    ? `execution stopped because ${waits.steps.length > 0 ? stepList(waits.steps) : 'a step'} failed; resume it to go on`
    : waits.reason

/** FR-638: "Waiting: shares App.tsx with step 3." The API's reason names the steps. */
export function waitText(waits: StepWait, paused = false): string {
  const next =
    waits.kind === 'blocked_step' && waits.steps.length > 1
      ? 'New steps start once an Owner decides their escalation gates.'
      : isKnownKind(waits.kind)
        ? whatNext[waits.kind]
        : null
  return `Waiting: ${reasonOf(waits, paused)}.${next ? ` ${next}` : ''}`
}

/** FR-638: why execution is on hold, as a sentence: a step's job failed for good, and nothing starts until someone presses Start or Resume. */
export function onHoldText(steps: readonly ExecutionStep[], paused: boolean): string | null {
  const waits = steps.find((s) => s.waits?.kind === 'on_hold')?.waits
  const reason = waits && reasonOf(waits, paused)
  return reason ? `${reason.charAt(0).toUpperCase()}${reason.slice(1)}.` : null
}

/** FR-637: a finished change of the step didn't fit the branch, so it has run before; after the second time it runs on its own. */
export const runsAgain = (step: ExecutionStep): boolean =>
  (step.joinFailures ?? 0) > 0 && (step.status === 'pending' || step.status === 'in_progress')

/** History, not the cause of this run: a rejection by the Guardian since then keeps the count. */
export function RunsAgainNote({ step }: { step: ExecutionStep }) {
  if (!runsAgain(step)) {
    return null
  }
  return (
    <p className="flex items-start gap-1.5 text-sm">
      <RotateCcw aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
      <span className="min-w-0">
        {(step.joinFailures ?? 0) > 1
          ? "Earlier changes of this step didn't fit the branch, so no other step runs beside it."
          : "An earlier change of this step didn't fit the branch."}
      </span>
    </p>
  )
}

/** FR-638: why a step hasn't started. */
export function StepWaitNote({ waits, paused = false }: { waits: StepWait | null | undefined; paused?: boolean }) {
  if (!waits) {
    return null
  }
  return (
    <p className="flex items-start gap-1.5 text-sm">
      <Clock aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
      <span className="min-w-0 break-words">{waitText(waits, paused)}</span>
    </p>
  )
}
