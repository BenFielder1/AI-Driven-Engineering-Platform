import type { ReactNode } from 'react'

import { formatDateTime } from '../../lib/format'
import { cn } from '../../lib/utils'

/** FR-567: one choice on a gate and what it does, as one sentence that starts with the choice ("Approve starts …"). */
export interface GateConsequence {
  action: string
  text: string
}

/** FR-567: a decided gate's record: who (as the API names them), when, and the comment. */
export interface GateDecisionRecord {
  by: ReactNode
  at: string | null
  comment: string | null
}

/** FR-567: the "What each choice does" list (also on cards that keep their own layout, such as Overview's). */
export function GateConsequenceList({ consequences }: { consequences: readonly GateConsequence[] }) {
  if (consequences.length === 0) {
    return null
  }
  return (
    <div>
      <p className="text-xs text-muted-foreground">What each choice does</p>
      <ul aria-label="What each choice does" className="mt-1 flex flex-col gap-0.5" data-testid="gate-consequences">
        {consequences.map((c) => (
          <li key={c.action} data-action={c.action}>
            {c.text}
          </li>
        ))}
      </ul>
    </div>
  )
}

export interface GateCardProps {
  /** The heading's id; the card is labelled by it and the actions are described by it. */
  titleId: string
  title: ReactNode
  headingLevel?: 2 | 3 | 4
  /** The §4.127 status badge and any kind or overdue badges. */
  badges?: ReactNode
  /** What is being decided: the artefact and version, a link where the host has one. */
  decides?: ReactNode
  /** The gate's reviewer copy from its definition. */
  description?: ReactNode
  /** Extra facts (project, pipeline, run, stage, waiting time) as `<dt>`/`<dd>` pairs. */
  facts?: ReactNode
  /** What each choice does; `null` while it is being worked out (nothing shows rather than a guess). */
  consequences?: readonly GateConsequence[] | null
  /** A payload the decider must see (a tool call, an external payload, variants). */
  payload?: ReactNode
  /** The Why panel (FR-568), collapsed. */
  why?: ReactNode
  /** The decide controls (each irreversible one opens a confirmation), or a note saying who decides. */
  actions?: ReactNode
  /** Once decided. */
  decision?: GateDecisionRecord | null
  /** Home's form: no description or payload. */
  compact?: boolean
  /** FR-572: the card's element id, so a timeline entry can scroll to it and focus it. */
  anchorId?: string
  testId?: string
  className?: string
}

/**
 * FR-567: a gate as a card, the same layout on the run page, the gate inbox and Build project gates: what is decided,
 * what each choice does, the Why panel, the actions and, once decided, who decided, when and the comment. The host
 * supplies the words (`gateConsequences` for engine gates, `buildGateConsequences` for Build gates).
 */
export function GateCard({
  titleId,
  title,
  headingLevel = 3,
  badges,
  decides,
  description,
  facts,
  consequences,
  payload,
  why,
  actions,
  decision,
  compact = false,
  anchorId,
  testId,
  className,
}: GateCardProps) {
  const Heading = `h${String(headingLevel)}` as 'h2' | 'h3' | 'h4'
  return (
    <li
      id={anchorId}
      tabIndex={anchorId ? -1 : undefined}
      aria-labelledby={titleId}
      data-testid={testId}
      data-slot="gate-card"
      className={cn(
        'flex flex-col gap-3 py-4 first:pt-0 last:pb-0 sm:flex-row sm:items-start sm:justify-between',
        anchorId && 'scroll-mt-56 rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring',
        className,
      )}
    >
      <div className="flex min-w-0 flex-1 flex-col gap-2 text-sm">
        <div className="flex flex-wrap items-center gap-2">
          <Heading id={titleId} className={headingLevel === 2 ? 'text-base font-semibold' : 'text-sm font-semibold'}>
            {title}
          </Heading>
          {badges}
        </div>
        {decides && <p data-testid="gate-decides">Decides on {decides}</p>}
        {!compact && description}
        {facts && <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">{facts}</dl>}
        {consequences && <GateConsequenceList consequences={consequences} />}
        {!compact && payload && <div className="mt-1">{payload}</div>}
        {decision && (
          <p className="text-muted-foreground" data-testid="gate-decision-record">
            Decided by <span className="text-foreground">{decision.by}</span>
            {decision.at && (
              <>
                {' · '}
                <time dateTime={decision.at}>{formatDateTime(decision.at)}</time>
              </>
            )}
            {decision.comment && <span className="mt-1 block whitespace-pre-wrap break-words text-foreground">“{decision.comment}”</span>}
          </p>
        )}
        {why}
      </div>
      {actions && <div className="flex min-h-9 shrink-0 flex-wrap items-start gap-2 sm:min-w-44 sm:justify-end">{actions}</div>}
    </li>
  )
}
