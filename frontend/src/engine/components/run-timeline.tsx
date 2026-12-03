import { useEffect, useRef } from 'react'

import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { EmptyState, ErrorState, LoadingState } from '../../components/ui/states'
import { useRunTimeline } from '../api/hooks'
import { scrollBehavior, useStageFocus } from '../canvas/stage-focus'
import type { TimelineItem } from '../api/types'
import { formatDateTime } from '../../lib/format'
import { cn } from '../../lib/utils'
import { timelineKindLabels, type DefinitionLabels } from '../labels'
import { describeEntry } from '../timeline-text'
import { useNewEntriesAnnouncement } from './use-new-entries'

/** FR-363: route and veto transitions are labelled entries. */
const flagLabels = { routed: 'Routed back', vetoed: 'Vetoed' } as const

/**
 * One entry: its kind, time, a one-line title, the facts (with its branch, variant, item, follow-up or turn) and any
 * reason, comment, error or veto findings. FR-395: skipped declared outcomes show as a neutral note, never as a veto.
 */
export function TimelineEntry({ item, labels }: { item: TimelineItem; labels: DefinitionLabels }) {
  const text = describeEntry(item, labels)
  return (
    <div className="min-w-0" data-kind={item.kind}>
      <p className="flex flex-wrap items-baseline gap-x-2 text-xs text-muted-foreground">
        <span className="font-medium uppercase tracking-wide">{timelineKindLabels[item.kind]}</span>
        <time dateTime={item.at}>{formatDateTime(item.at)}</time>
      </p>
      <p className="mt-0.5 flex flex-wrap items-center gap-2 break-words font-medium">
        <span>{text.title}</span>
        {text.flag && <Badge tone={text.flag === 'vetoed' ? 'danger' : 'warning'}>{flagLabels[text.flag]}</Badge>}
      </p>
      {text.facts.length > 0 && <p className="break-words text-sm text-muted-foreground">{text.facts.join(' · ')}</p>}
      {text.note && (
        <p className="mt-1 whitespace-pre-wrap break-words text-sm">
          {text.flag === 'vetoed' && <span className="sr-only">Veto findings: </span>}
          {text.note}
        </p>
      )}
      {text.feedback && (
        <div
          role="note"
          aria-label="Feedback given to this attempt"
          className={`mt-1 rounded-md border px-3 py-2 text-sm ${text.feedback.vetoCause ? 'border-destructive/40 bg-destructive/5' : 'border-border bg-muted/40'}`}
          data-testid="agent-feedback"
        >
          <p className="flex flex-wrap items-center gap-2 font-medium">
            <Badge tone={text.feedback.vetoCause ? 'danger' : 'info'}>Feedback</Badge>
            <span className="break-words">{text.feedback.cause}</span>
          </p>
          {text.feedback.body && <pre className="mt-1 whitespace-pre-wrap break-words font-sans text-sm">{text.feedback.body}</pre>}
        </div>
      )}
      {text.stageError && (
        <div
          role="group"
          aria-label="Stage error"
          className="mt-1 rounded-md border border-destructive/40 bg-destructive/5 px-3 py-2 text-sm"
          data-testid="stage-error"
        >
          <p className="flex flex-wrap items-center gap-2 font-medium">
            <Badge tone="danger">Error</Badge>
            <span className="break-words">{text.stageError.message}</span>
          </p>
          {text.stageError.detail && <p className="mt-1 whitespace-pre-wrap break-words text-muted-foreground">{text.stageError.detail}</p>}
        </div>
      )}
      {text.warnings && (
        <div role="note" aria-label="Outcomes not recorded" className="mt-1 rounded-md border border-border bg-muted/40 px-3 py-2 text-sm" data-testid="outcome-notes">
          <p className="flex flex-wrap items-center gap-2 font-medium">
            <Badge tone="neutral">Outcomes not recorded</Badge>
          </p>
          <ul className="mt-1 list-disc pl-5">
            {text.warnings.map((w, i) => (
              <li key={i} className="whitespace-pre-wrap break-words">
                {w}
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  )
}

/**
 * FR-300, FR-306: the run's timeline in time order (transitions, stage entries, agent runs, gate events and artifact
 * versions), 50 at a time with "Load more" following the cursor. Live messages refetch it, and entries they add are
 * announced in a polite live region (SPEC §7).
 */
export function RunTimeline({ runId, labels }: { runId: string; labels: DefinitionLabels }) {
  const timeline = useRunTimeline(runId)
  const items = timeline.data?.pages.flatMap((page) => page.items) ?? []
  const { announcement, paging } = useNewEntriesAnnouncement(items.length, timeline.isSuccess)
  const focus = useStageFocus()
  const listRef = useRef<HTMLOListElement>(null)
  // FR-450: a stage picked in the run graph scrolls to (and focuses) its newest entry here.
  useEffect(() => {
    if (focus.seq === 0 || focus.stageId === null) {
      return
    }
    const entries = listRef.current?.querySelectorAll<HTMLElement>(`[data-stage-id="${CSS.escape(focus.stageId)}"]`)
    const target = entries && entries.length > 0 ? entries[entries.length - 1] : undefined
    if (target) {
      target.scrollIntoView({ block: 'center', behavior: scrollBehavior() })
      target.focus({ preventScroll: true })
    }
  }, [focus.seq, focus.stageId])
  const liveRegion = (
    <p role="status" aria-live="polite" aria-atomic="true" className="sr-only" data-testid="timeline-live-region">
      {announcement}
    </p>
  )

  if (timeline.isPending) {
    return <LoadingState label="Loading the timeline…" />
  }
  if (timeline.isError) {
    return <ErrorState error={timeline.error} onRetry={() => void timeline.refetch()} title="The timeline couldn't load" />
  }
  if (items.length === 0) {
    return (
      <>
        {liveRegion}
        <EmptyState title="Nothing has happened in this run yet" />
      </>
    )
  }
  return (
    <div className="flex flex-col gap-3">
      {liveRegion}
      <ol ref={listRef} className="flex flex-col" aria-label="Timeline, oldest first">
        {items.map((item) => (
          <li
            key={`${item.kind}-${item.id}`}
            data-stage-id={item.stageId ?? undefined}
            data-picked={focus.stageId !== null && item.stageId === focus.stageId ? 'true' : undefined}
            tabIndex={-1}
            className={cn(
              'border-l-2 py-2 pl-4 outline-none focus-visible:ring-2 focus-visible:ring-ring',
              focus.stageId !== null && item.stageId === focus.stageId ? 'border-primary bg-muted/40' : 'border-border',
            )}
          >
            <TimelineEntry item={item} labels={labels} />
          </li>
        ))}
      </ol>
      {timeline.hasNextPage && (
        <Button
          variant="secondary"
          className="self-start"
          onClick={() => {
            paging(() => timeline.fetchNextPage())
          }}
          pending={timeline.isFetchingNextPage}
          pendingLabel="Loading more…"
        >
          Load more
        </Button>
      )}
    </div>
  )
}
