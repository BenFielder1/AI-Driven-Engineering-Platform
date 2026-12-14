import { CircleAlert } from 'lucide-react'
import type { ReactNode } from 'react'

import { cn } from '../../lib/utils'

export interface FailureCalloutProps {
  /** A short heading ("The stages couldn't load"); optional where the surrounding entry already names the failure. */
  title?: ReactNode
  /** 1. What happened: a plain sentence, from the errorCode copy in `src/lib/errors` (never a bare code). */
  happened: ReactNode
  /** The recorded detail under it (the stage error's own text), when there is one. */
  detail?: ReactNode
  /** 2. What Tevrin did, only what the data shows ("Tried 3 times, then stopped the run at …"); omitted when unknown. */
  did?: ReactNode
  /** 3. What you can do: the code's "what you can do" line (`nextStepFor`, `nextStepForCode`) or the host's words. */
  canDo: ReactNode
  /** The actions that exist here (Try again, Start run, Open the artifact, a docs link). */
  actions?: ReactNode
  /** `alert` for a failure that just happened (load errors, a refused decision); `group` for a recorded one. */
  role?: 'alert' | 'group'
  /** The accessible name of a `group` ("Stage error"). */
  label?: string
  testId?: string
  className?: string
}

/**
 * FR-571: a failure in three parts: what happened, what Tevrin did, and what you can do. Used for run failures, stage
 * errors (FR-408), tool-call failures, gate errors and the shared page-level error state (`ErrorState`). Colour isn't the
 * only signal: the icon and the three labels say it is a failure.
 */
export function FailureCallout({ title, happened, detail, did, canDo, actions, role, label, testId, className }: FailureCalloutProps) {
  return (
    <div
      role={role}
      aria-label={role === 'group' ? label : undefined}
      data-slot="failure-callout"
      data-testid={testId}
      className={cn('rounded-lg border border-l-4 border-destructive bg-destructive/10 p-3 text-sm text-foreground', className)}
    >
      {title && (
        <p className="mb-2 flex items-start gap-2 font-semibold">
          <CircleAlert aria-hidden className="mt-0.5 size-4 shrink-0 text-destructive" />
          <span className="min-w-0 break-words">{title}</span>
        </p>
      )}
      <dl className="grid gap-x-3 gap-y-1.5 sm:grid-cols-[auto_1fr]">
        <dt className="text-xs font-medium text-muted-foreground sm:pt-0.5">What happened</dt>
        <dd className="min-w-0 break-words" data-part="happened">
          {happened}
          {detail && <span className="mt-1 block whitespace-pre-wrap break-words text-muted-foreground">{detail}</span>}
        </dd>
        {did && (
          <>
            <dt className="text-xs font-medium text-muted-foreground sm:pt-0.5">What Tevrin did</dt>
            <dd className="min-w-0 break-words" data-part="did">
              {did}
            </dd>
          </>
        )}
        <dt className="text-xs font-medium text-muted-foreground sm:pt-0.5">What you can do</dt>
        <dd className="min-w-0 break-words" data-part="can-do">
          {canDo}
          {actions && <span className="mt-2 flex flex-wrap items-center gap-2">{actions}</span>}
        </dd>
      </dl>
    </div>
  )
}
