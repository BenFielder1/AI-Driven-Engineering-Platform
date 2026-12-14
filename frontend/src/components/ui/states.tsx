import type { ReactNode } from 'react'

import { SegmentLoader } from '../brand/segment-indicator'
import { PendingMark, EmptyState as SharedEmptyState } from '../shared/empty-state'
import { PageHeader as SharedPageHeader } from '../shared/page-header'
import { FailureCallout } from '../shared/failure-callout'
import { errorMessage, nextStepFor, type ErrorContext } from '../../lib/errors'
import { useDocumentTitle } from '../../lib/use-document-title'
import { cn } from '../../lib/utils'
import { Button } from './button'

/**
 * An inline loading line (for sections; whole layouts use the Skeleton* placeholders). FR-553: the indicator is the
 * segment loader (one signal segment stepping clockwise), decorative because the label says it.
 */
export function LoadingState({ label = 'Loading…', className }: { label?: string; className?: string }) {
  return (
    <p role="status" aria-live="polite" className={cn('flex items-center gap-2 py-6 text-sm text-muted-foreground', className)}>
      <SegmentLoader size={16} decorative />
      {label}
    </p>
  )
}

/**
 * The shared page-level load error (FR-571): a `FailureCallout` saying what happened (the code's copy), what Tevrin did
 * (a load changes nothing) and what you can do (the code's "what you can do" line, and Try again where it can help).
 */
export function ErrorState({ error, onRetry, title = "Something went wrong", context }: {
  error: unknown
  onRetry?: () => void
  title?: string
  /** Selects context-specific copy from `contextualErrorMessages`. */
  context?: ErrorContext
}) {
  return (
    <FailureCallout
      role="alert"
      title={title}
      happened={errorMessage(error, context)}
      did="Nothing was changed."
      canDo={nextStepFor(error)}
      actions={
        onRetry && (
          <Button variant="secondary" onClick={onRetry}>
            Try again
          </Button>
        )
      }
    />
  )
}

/**
 * A compact "nothing here yet" block for sections inside a panel (pages use the shared EmptyState), with the pending
 * mark (FR-556, FR-573).
 */
export function EmptyState({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div data-testid="empty-state-inline" className="flex flex-col items-center gap-2 rounded-lg border border-dashed border-border px-6 py-8 text-center">
      <PendingMark size={24} />
      <p className="font-medium">{title}</p>
      {children && <div className="text-sm text-muted-foreground">{children}</div>}
    </div>
  )
}

/** A whole page the user can't see (403): the forbidden EmptyState with the page's h1. */
export function ForbiddenState({ children }: { children?: ReactNode }) {
  useDocumentTitle('No access')
  return (
    <SharedEmptyState
      variant="forbidden"
      headingLevel={1}
      title="You don't have access to this page"
      description={children ?? 'Ask an administrator if you think you should.'}
      className="my-6"
    />
  )
}

/** Page title (h1) with actions on the right: the shared PageHeader. */
export function PageHeader({ title, description, children }: { title: string; description?: ReactNode; children?: ReactNode }) {
  return <SharedPageHeader title={title} description={description} actions={children} className="mb-6" />
}
