import { useEffect, useRef, useState } from 'react'

import { FailureCallout } from '../../components/shared/failure-callout'
import { StatusWord } from '../../components/shared/status-badge'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { SelectField } from '../../components/ui/select-field'
import { EmptyState, ErrorState, LoadingState } from '../../components/ui/states'
import { nextStepForCode } from '../../lib/errors'
import { formatDateTime } from '../../lib/format'
import { engineRunStatus } from '../../lib/status'
import { cn } from '../../lib/utils'
import { useRunTimeline } from '../api/hooks'
import type { PipelineDefinition, PipelineRun, TimelineItem } from '../api/types'
import { scrollBehavior, useStageFocus } from '../canvas/stage-focus'
import { timelineKindLabels, type DefinitionLabels } from '../labels'
import { describeEntry, stageErrorCode, stageErrorText } from '../timeline-text'
import { useArtifactFocus } from './artifact-focus'
import { focusGateCard } from './gate-anchor'
import {
  announceArrivals,
  entryCategories,
  entryCategoryLabels,
  filterEntries,
  latestOfStage,
  stageAgentKey,
  stageFailureFacts,
  useVerbosity,
  type EntryCategory,
  type StageFailureFacts,
  type Verbosity,
} from './timeline-model'
import { useNewEntriesAnnouncement } from './use-new-entries'
import { VALIDATION_REJECTED_PREFIX } from './run-why'

/** FR-363: route and veto transitions are labelled entries. */
const flagLabels = { routed: 'Routed back', vetoed: 'Vetoed' } as const

/**
 * FR-571: what to do about a failure whose code Tevrin doesn't know (or that has none), where the page offers nothing
 * more. A host that can start a run passes its own line (`fallbackStep`).
 */
export const STAGE_FALLBACK_STEP = 'Check the stage’s inputs and settings.'

/**
 * One entry: its kind, time, a one-line title, the facts (with its branch, variant, item, follow-up or turn) and any
 * reason, comment, error or veto findings. FR-395: skipped declared outcomes show as a neutral note, never as a veto.
 * FR-571: a stage error, and an agent run's error (such as a blocked tool call), show as a `FailureCallout`; `failure`
 * adds what Tevrin did (the attempts, and whether the run stopped there) where the page knows the run.
 */
export function TimelineEntry({
  item,
  labels,
  failure,
  fallbackStep = STAGE_FALLBACK_STEP,
}: {
  item: TimelineItem
  labels: DefinitionLabels
  failure?: StageFailureFacts
  /** FR-571: the "what you can do" line for a failure without a known code, worded for what this page can do. */
  fallbackStep?: string
}) {
  const text = describeEntry(item, labels)
  // A rejected attempt's findings are check results (the Why panel lists them), shown as the note they are.
  const agentError = item.kind === 'agent_run' && item.error?.trim() && !item.error.startsWith(VALIDATION_REJECTED_PREFIX) ? item.error : null
  const agentFailure = agentError ? stageErrorText(agentError) : undefined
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
      {text.note && !agentFailure && (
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
        <FailureCallout
          role="group"
          label="Stage error"
          testId="stage-error"
          className="mt-1"
          title={`${labels.stage(item.stageId)} failed`}
          happened={text.stageError.message}
          detail={text.stageError.detail}
          did={failure?.did ?? undefined}
          canDo={nextStepForCode(stageErrorCode(item.error)) ?? fallbackStep}
        />
      )}
      {agentFailure && (
        <FailureCallout
          role="group"
          label="Agent run error"
          testId="agent-run-error"
          className="mt-1"
          happened={agentFailure.message}
          detail={agentFailure.detail}
          canDo={nextStepForCode(stageErrorCode(agentError)) ?? fallbackStep}
        />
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

const receiptLink = 'min-h-6 text-sm font-medium text-primary underline underline-offset-2'

/**
 * FR-572: an entry's receipts on a run page: an artefact version opens that version, and its changes from the previous
 * version, in the run's Artifacts section; a gate entry opens its gate card.
 */
function Receipts({ item, labels }: { item: TimelineItem; labels: DefinitionLabels }) {
  const open = useArtifactFocus().openArtifact
  if (item.kind === 'artifact_version' && open && item.artifactKey && item.artifactVersion != null) {
    const { artifactKey: key, artifactVersion: version } = item
    const name = `${labels.artifact(key)} v${String(version)}`
    return (
      <p className="mt-1 flex flex-wrap gap-x-4">
        <button type="button" className={receiptLink} aria-label={`Open ${name}`} onClick={() => { open(key, version) }}>
          Open v{version}
        </button>
        {version > 1 && (
          <button
            type="button"
            className={receiptLink}
            aria-label={`Changes in ${name} from the previous version`}
            onClick={() => {
              open(key, version, 'changes')
            }}
          >
            Changes from the previous version
          </button>
        )}
      </p>
    )
  }
  const gateId = item.gateId
  const shown = item.gateStatus === 'pending' || item.gateStatus === 'approved' || item.gateStatus === 'rejected'
  if ((item.kind === 'gate_decided' || item.kind === 'gate_created') && gateId && shown) {
    return (
      <p className="mt-1">
        <button
          type="button"
          className={receiptLink}
          aria-label={`Open the gate card for ${labels.gate(gateId, item.gateType)}`}
          onClick={() => {
            focusGateCard(gateId)
          }}
        >
          Open the gate card
        </button>
      </p>
    )
  }
  return null
}

function VerbosityToggle({ value, onChange }: { value: Verbosity; onChange: (v: Verbosity) => void }) {
  const button = (v: Verbosity, text: string) => (
    <button
      type="button"
      aria-pressed={value === v}
      onClick={() => {
        onChange(v)
      }}
      className={cn('min-h-8 rounded-md border border-border px-3 text-sm', value === v ? 'bg-primary text-primary-foreground' : 'bg-card hover:bg-muted')}
    >
      {text}
    </button>
  )
  return (
    <div role="group" aria-label="Detail" className="flex gap-2">
      {button('summary', 'Summary')}
      {button('detailed', 'Detailed')}
    </div>
  )
}

/** FR-570: the run's current step, pinned at the top of the timeline: its stage, the §4.127 word and its last entry's kind and time. */
function CurrentStep({ run, items, labels, canAct }: { run: PipelineRun; items: readonly TimelineItem[]; labels: DefinitionLabels; canAct: boolean }) {
  const latest = latestOfStage(items, run.currentStage)
  return (
    <div className="sticky top-0 z-10 border-b border-border bg-card pb-2" data-testid="timeline-current-step">
      <p className="text-xs text-muted-foreground">Current step</p>
      <p className="flex flex-wrap items-center gap-2 font-medium">
        <span className="break-words">{run.currentStageTitle ?? labels.stage(run.currentStage)}</span>
        <StatusWord status={engineRunStatus(run.status, canAct)} />
      </p>
      {/* The kind and time only: the entry itself is in the list below. */}
      {latest && (
        <p className="break-words text-xs text-muted-foreground">
          {`Last event: ${timelineKindLabels[latest.kind].toLowerCase()}, `}
          <time dateTime={latest.at}>{formatDateTime(latest.at)}</time>
        </p>
      )}
    </div>
  )
}

/**
 * FR-300, FR-306, FR-570: the run's timeline in time order (transitions, stage entries, agent runs, gate events and
 * artifact versions), 50 at a time with "Load more" following the cursor.
 * - The current step is pinned at the top (with `run`).
 * - Filters by entry kind and by stage; a stage picked in the run graph is the stage filter, and **Clear** removes it.
 * - **Summary** shows stage entries, gates, artefact versions and failures; **Detailed** everything (remembered).
 * - Live messages refetch it; new entries append inside the list's own scroll area, so what the user reads stays put,
 *   and a polite live region announces them, naming gates raised and failures.
 * - FR-572: artefact versions and gate entries carry their receipts.
 */
export function RunTimeline({
  runId,
  labels,
  run,
  canAct = false,
  definition,
  fallbackStep,
}: {
  runId: string
  labels: DefinitionLabels
  /** The run, for the pinned current step and what Tevrin did about a failure. */
  run?: PipelineRun
  /** FR-565: the viewer can decide the run's gate or supply its input. */
  canAct?: boolean
  /** The run's pinned definition: which agent is the stage's own (its attempts, FR-571). */
  definition?: PipelineDefinition | undefined
  /** FR-571: the host's "what you can do" line for a failure without a known code. */
  fallbackStep?: string
}) {
  const timeline = useRunTimeline(runId)
  const items = timeline.data?.pages.flatMap((page) => page.items) ?? []
  const { announcement, paging } = useNewEntriesAnnouncement(
    items.length,
    timeline.isSuccess,
    (from) => announceArrivals(items.slice(from), labels),
    timeline.data?.pages.length,
  )
  const focus = useStageFocus()
  const [category, setCategory] = useState<EntryCategory | null>(null)
  const [verbosity, setVerbosity] = useVerbosity()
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
  const stageIds = [...new Set(items.flatMap((i) => (i.stageId ? [i.stageId] : [])))]
  if (focus.stageId !== null && !stageIds.includes(focus.stageId)) {
    stageIds.push(focus.stageId)
  }
  const shown = filterEntries(items, { category, stageId: focus.stageId, verbosity })
  const filtered = category !== null || focus.stageId !== null
  return (
    <div className="flex flex-col gap-3">
      {liveRegion}
      <div className="flex flex-wrap items-end gap-3" data-testid="timeline-filters">
        <VerbosityToggle value={verbosity} onChange={setVerbosity} />
        <SelectField
            label="Show"
            value={category ?? ''}
            onChange={(e) => {
              const value = e.target.value
              setCategory(entryCategories.find((c) => c === value) ?? null)
            }}
          >
            <option value="">All kinds</option>
            {entryCategories.map((c) => (
              <option key={c} value={c}>
                {entryCategoryLabels[c]}
              </option>
            ))}
        </SelectField>
        <SelectField
            label="Stage"
            value={focus.stageId ?? ''}
            onChange={(e) => {
              if (e.target.value) {
                focus.focusStage(e.target.value)
              } else {
                focus.clearStage()
              }
            }}
          >
            <option value="">All stages</option>
            {stageIds.map((id) => (
              <option key={id} value={id}>
                {labels.stage(id)}
              </option>
            ))}
        </SelectField>
        {filtered && (
          <Button
            variant="secondary"
            className="min-h-8 py-1"
            onClick={() => {
              setCategory(null)
              focus.clearStage()
            }}
          >
            Clear
          </Button>
        )}
      </div>
      {focus.stageId !== null && (
        <p className="text-sm text-muted-foreground" data-testid="timeline-stage-filter">
          Showing “{labels.stage(focus.stageId)}” only.
        </p>
      )}
      <div className="flex max-h-[40rem] flex-col overflow-y-auto pr-1 [overflow-anchor:auto]" data-testid="timeline-scroll">
        {run && <CurrentStep run={run} items={items} labels={labels} canAct={canAct} />}
        {shown.length === 0 ? (
          <p className="py-6 text-sm text-muted-foreground">No entries match these filters.</p>
        ) : (
          <ol ref={listRef} className="flex flex-col" aria-label="Timeline, oldest first">
            {shown.map((item) => {
              const failure =
                item.kind === 'stage_entered' && item.error?.trim()
                  ? stageFailureFacts(items, items.indexOf(item), run, labels, {
                      agentKey: stageAgentKey(definition, item.stageId),
                      complete: !timeline.hasNextPage,
                    })
                  : undefined
              return (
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
                  <TimelineEntry item={item} labels={labels} failure={failure} {...(fallbackStep ? { fallbackStep } : {})} />
                  <Receipts item={item} labels={labels} />
                </li>
              )
            })}
          </ol>
        )}
      </div>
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
