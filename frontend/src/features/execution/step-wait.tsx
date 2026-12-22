import { Clock } from 'lucide-react'

import type { ExecutionStep, StepWait, StepWaitKind } from './execution-api'

/** What ends the wait, where the reason alone doesn't say. */
const whatNext: Record<StepWaitKind, string | null> = {
  dependencies: null,
  blocked_step: 'New steps start once an Owner decides its escalation gate.',
  rate_limit: 'New steps start again when it passes.',
  clash: null,
  limit: null,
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

/**
 * FR-638: a step whose wait isn't one of the kinds above, which all end by themselves or at a gate. It may need someone to
 * press Start (a step's job failed for good), so its reason is shown beside that button.
 */
export const heldStep = (steps: readonly ExecutionStep[]): ExecutionStep | undefined =>
  steps.find((s) => s.waits && !isKnownKind(s.waits.kind))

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
