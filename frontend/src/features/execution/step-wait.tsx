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

/** FR-638: "Waiting: shares App.tsx with step 3." The API's reason names the steps. */
export function waitText(waits: StepWait): string {
  const next =
    waits.kind === 'blocked_step' && waits.steps.length > 1
      ? 'New steps start once an Owner decides their escalation gates.'
      : isKnownKind(waits.kind)
        ? whatNext[waits.kind]
        : null
  return `Waiting: ${waits.reason}.${next ? ` ${next}` : ''}`
}

/** FR-638: why execution is on hold, as a sentence: a step's job failed for good, and nothing starts until someone presses Start. */
export function onHoldText(steps: readonly ExecutionStep[]): string | null {
  const reason = steps.find((s) => s.waits?.kind === 'on_hold')?.waits?.reason
  return reason ? `${reason.charAt(0).toUpperCase()}${reason.slice(1)}.` : null
}

/** FR-637: a step whose finished change didn't fit the branch runs again, and after the second time on its own. */
export const runsAgain = (step: ExecutionStep): boolean =>
  (step.joinFailures ?? 0) > 0 && (step.status === 'pending' || step.status === 'in_progress')

export function RunsAgainNote({ step }: { step: ExecutionStep }) {
  if (!runsAgain(step)) {
    return null
  }
  return (
    <p className="flex items-start gap-1.5 text-sm">
      <RotateCcw aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
      <span className="min-w-0">
        {(step.joinFailures ?? 0) > 1
          ? "Its finished change didn't fit the branch more than once, so it runs again with no other step beside it."
          : "Its finished change didn't fit the branch, so it runs again."}
      </span>
    </p>
  )
}

/** FR-638: why a step hasn't started. */
export function StepWaitNote({ waits }: { waits: StepWait | null | undefined }) {
  if (!waits) {
    return null
  }
  return (
    <p className="flex items-start gap-1.5 text-sm">
      <Clock aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
      <span className="min-w-0 break-words">{waitText(waits)}</span>
    </p>
  )
}
