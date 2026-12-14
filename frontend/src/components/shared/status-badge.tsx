import { Hand } from 'lucide-react'
import type { ReactNode } from 'react'

import { lifecycleStatus, type LifecycleStatus, type Status, type StatusStyle } from '../../lib/status'
import { cn } from '../../lib/utils'

export type { LifecycleStatus } from '../../lib/status'

/**
 * Badge tones (FR-205, §4.31): neutral slate, info indigo, success emerald, warning amber, destructive rose; FR-565
 * adds `filled`, used only for "Waiting for you" (§4.127).
 */
export type StatusTone = StatusStyle

const toneSurface: Record<StatusTone, string> = {
  success: 'border-success/40 bg-success/15 text-foreground',
  warning: 'border-warning/50 bg-warning/15 text-foreground',
  destructive: 'border-destructive/40 bg-destructive/15 text-foreground',
  info: 'border-primary/40 bg-primary/15 text-foreground',
  neutral: 'border-border bg-muted text-foreground',
  // FR-565: the signal colour (`--signal` is `--primary`, tokens.test FR554_signal), so the label is
  // `primary-foreground` on `primary`, an AA pair in both themes (TEXT_PAIRS).
  filled: 'border-primary bg-primary text-primary-foreground',
}

const toneDot: Record<Exclude<StatusTone, 'filled'>, string> = {
  success: 'bg-success',
  warning: 'bg-warning',
  destructive: 'bg-destructive',
  info: 'bg-primary',
  neutral: 'bg-muted-foreground',
}

/**
 * A dot plus a label on a tinted pill (FR-205): colour is never the only signal, and the label stays `foreground` for
 * AA in both themes (tinted pairs in tokens.test.ts). `pulse` animates the dot for live states (Running); the pulse is
 * opacity only and stops under prefers-reduced-motion. The `filled` tone (FR-565, "Waiting for you") is the signal
 * colour with a hand icon in place of the dot.
 */
export function StatusBadge({
  tone,
  children,
  pulse = false,
  className,
}: {
  tone: StatusTone
  children: ReactNode
  pulse?: boolean
  className?: string
}) {
  return (
    <span
      data-tone={tone}
      data-slot="status-badge"
      className={cn(
        'inline-flex w-fit shrink-0 items-center gap-1.5 rounded-full border px-2 py-0.5 text-xs font-medium whitespace-nowrap',
        toneSurface[tone],
        className,
      )}
    >
      {tone === 'filled' ? (
        <Hand aria-hidden data-icon="hand" className="size-3" />
      ) : (
        <span aria-hidden data-pulse={pulse || undefined} className={cn('size-1.5 rounded-full', toneDot[tone], pulse && 'motion-safe:animate-pulse')} />
      )}
      {children}
    </span>
  )
}

/** FR-565: a §4.127 status (from `src/lib/status.ts`) as a badge: its word, style and pulse. */
export function StatusWord({ status, className }: { status: Status; className?: string }) {
  return (
    <StatusBadge tone={status.style} pulse={status.pulse} className={className}>
      {status.word}
    </StatusBadge>
  )
}

/**
 * The lifecycle statuses with a fixed look (§4.31), derived from §4.127 (FR-565): Locked neutral, In review "Waiting for
 * approval" (neutral; "Waiting for you" when the viewer can act, see `LifecycleStatusBadge`), Approved success, Failed
 * destructive, Running info and pulsing.
 */
export const LIFECYCLE_STATUS_STYLES: Record<LifecycleStatus, { tone: StatusTone; label: string; pulse: boolean }> = Object.fromEntries(
  (['locked', 'in_review', 'approved', 'failed', 'running'] as const).map((status) => {
    const s = lifecycleStatus(status)
    return [status, { tone: s.style, label: s.word, pulse: s.pulse }]
  }),
) as Record<LifecycleStatus, { tone: StatusTone; label: string; pulse: boolean }>

/**
 * A lifecycle status badge with its standard tone and label; `children` overrides the label (e.g. "Running · 2/5").
 * `canAct` (FR-565): the viewer may decide what is in review, so it reads "Waiting for you", filled.
 */
export function LifecycleStatusBadge({
  status,
  canAct = false,
  children,
  className,
}: {
  status: LifecycleStatus
  canAct?: boolean
  children?: ReactNode
  className?: string
}) {
  const style = lifecycleStatus(status, canAct)
  return (
    <StatusBadge tone={style.style} pulse={style.pulse} className={className}>
      {children ?? style.word}
    </StatusBadge>
  )
}
