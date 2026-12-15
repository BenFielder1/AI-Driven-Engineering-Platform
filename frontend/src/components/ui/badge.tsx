import type { ReactNode } from 'react'

import { StatusBadge, type StatusTone } from '../shared/status-badge'

/** `filled` (FR-565) is only for "Waiting for you" (§4.127); `danger` is the destructive tone. */
export type BadgeTone = 'neutral' | 'info' | 'success' | 'warning' | 'danger' | 'filled'

const toneMap: Record<BadgeTone, StatusTone> = {
  neutral: 'neutral',
  info: 'info',
  success: 'success',
  warning: 'warning',
  danger: 'destructive',
  filled: 'filled',
}

/** FR-565: a §4.127 style as a badge tone (`destructive` is `danger` here). */
export const badgeToneOf = (style: StatusTone): BadgeTone => (style === 'destructive' ? 'danger' : style)

/**
 * A small status label, drawn as the 0.2.0 StatusBadge (dot plus tinted pill, SPEC §7.1). Colour is decorative only: the
 * text always carries the meaning.
 */
export function Badge({
  tone = 'neutral',
  pulse = false,
  children,
  className = '',
}: {
  tone?: BadgeTone
  pulse?: boolean
  children: ReactNode
  className?: string
}) {
  return (
    <StatusBadge tone={toneMap[tone]} pulse={pulse} className={className}>
      {children}
    </StatusBadge>
  )
}
