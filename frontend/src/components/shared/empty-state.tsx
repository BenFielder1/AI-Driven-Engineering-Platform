import { AlertTriangle, Lock, PlugZap, type LucideIcon } from 'lucide-react'
import type { ReactNode } from 'react'

import { SegmentIndicator } from '../brand/segment-indicator'
import { cn } from '../../lib/utils'
import { panelClass } from './panel-class'

export type EmptyStateVariant = 'no_data' | 'not_started' | 'not_connected' | 'forbidden' | 'error'

/** The variants that start from nothing yet draw the pending mark (FR-556, FR-573); the others keep their icon. */
const icons: Record<Exclude<EmptyStateVariant, 'no_data' | 'not_started'>, LucideIcon> = {
  not_connected: PlugZap,
  forbidden: Lock,
  error: AlertTriangle,
}

const iconTone: Record<keyof typeof icons, string> = {
  not_connected: 'bg-primary/10 text-primary',
  forbidden: 'bg-muted text-muted-foreground',
  error: 'bg-destructive/10 text-destructive',
}

/**
 * FR-556, FR-573: the gate motif in an empty state, the mark with all six segments pending (faded ink, no current
 * segment, nothing moves). Decorative: the empty state's heading says what it means.
 */
export function PendingMark({ size = 32, className }: { size?: 24 | 32 | 40; className?: string }) {
  // §4.126: n stages, none done, and no current segment (the Cancelled rule) leaves every segment pending.
  return <SegmentIndicator n={6} c={0} word="Cancelled" size={size} decorative className={cn('text-muted-foreground', className)} />
}

/**
 * Typed empty state (FR-205, FR-573): a title, one sentence on what the area is for (`description`), and the real
 * actions that start something ("Start from an official pack", "Import a repository"). No data and not started draw the
 * pending mark (FR-556); not connected, forbidden and error keep their icon. `action` is ready-made controls so the
 * caller picks role-appropriate calls to action. `headingLevel` keeps the outline right.
 */
export function EmptyState({
  variant,
  title,
  description,
  action,
  bare = false,
  headingLevel = 2,
  className,
}: {
  variant: EmptyStateVariant
  title: string
  description?: ReactNode
  action?: ReactNode
  /** Without the panel surface (e.g. inside another card). */
  bare?: boolean
  headingLevel?: 1 | 2 | 3 | 4
  className?: string
}) {
  const Heading = headingLevel === 1 ? 'h1' : headingLevel === 3 ? 'h3' : headingLevel === 4 ? 'h4' : 'h2'
  return (
    <div
      data-testid="empty-state"
      data-variant={variant}
      role={variant === 'error' ? 'alert' : undefined}
      className={cn(!bare && panelClass, 'flex flex-col items-center justify-center gap-3 px-6 py-10 text-center', className)}
    >
      {variant === 'no_data' || variant === 'not_started' ? (
        <PendingMark />
      ) : (
        <EmptyIcon variant={variant} />
      )}
      <div className="max-w-md space-y-1">
        <Heading className="text-base">{title}</Heading>
        {description && <div className="text-sm text-muted-foreground">{description}</div>}
      </div>
      {action && <div className="mt-1 flex flex-wrap justify-center gap-2">{action}</div>}
    </div>
  )
}

function EmptyIcon({ variant }: { variant: keyof typeof icons }) {
  const Icon = icons[variant]
  return (
    <span className={cn('flex size-10 items-center justify-center rounded-lg', iconTone[variant])}>
      <Icon className="size-5" aria-hidden />
    </span>
  )
}
