import { Hand, Pause, Play, RotateCcw, SkipForward } from 'lucide-react'
import { useEffect, useReducer, useRef, useState } from 'react'

import { SegmentIndicator } from '../../../components/brand/segment-indicator'
import { panelClass } from '../../../components/shared/panel-class'
import { StatusBadge } from '../../../components/shared/status-badge'
import { buttonClasses } from '../../../components/ui/button-classes'
import { Heading } from '../../../components/ui/heading'
import { Link } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import { DemoArtefacts, DemoTimeline } from '../components/demo/demo-artefacts'
import { DemoGateCard } from '../components/demo/demo-gate-card'
import { DemoGraph } from '../components/demo/demo-graph'
import {
  artefactsAt,
  atEnd,
  atGate,
  canAdvance,
  initialReplay,
  LAST_STEP,
  replayReducer,
  stageViews,
  timelineAt,
} from '../components/demo/demo-replay'
import { SiteLink } from '../components/site-link'
import { demoCopy, demoStages, demoSteps, GATE_STEP_INDEX, type DemoArtefactKey } from '../content/demo-run'
import { pageTitles } from '../content/headings'
import { docsLink } from '../content/site-nav'

/** How long Play shows each step. */
export const STEP_MS = 1400

/** The run word as a badge (§4.127): Running pulses, "Waiting for you" is the one filled style, Done is success. */
function RunWordBadge({ word }: { word: (typeof demoSteps)[number]['word'] }) {
  if (word === 'Waiting for you') {
    return (
      <span className="inline-flex items-center gap-1 rounded-full bg-signal px-2 py-0.5 text-xs font-medium text-primary-foreground">
        <Hand aria-hidden="true" className="size-3.5" />
        {word}
      </span>
    )
  }
  return (
    <StatusBadge tone={word === 'Done' ? 'success' : 'info'} pulse={word === 'Running'}>
      {word}
    </StatusBadge>
  )
}

/**
 * /demo (FR-561, D-1.0.0-92): a replay of one job-application run with example data, with no account and no API call.
 * The run header (FR-553's indicator), Play/Pause and Next step, the static run graph, the timeline, the gate card at
 * "Review and send it yourself" (the replay stops there until the visitor approves) and the artefacts. At the end:
 * "That's a Tevrin run. Build your own." Steps change without animation (the only motion is the indicator's pulse,
 * which is off under reduced motion).
 */
export function DemoPage() {
  const [state, dispatch] = useReducer(replayReducer, initialReplay)
  const [chosen, setChosen] = useState<DemoArtefactKey | undefined>(undefined)
  const viewerRef = useRef<HTMLHeadingElement>(null)
  const focusViewer = useRef(false)

  useEffect(() => {
    if (!state.playing) {
      return undefined
    }
    const timer = window.setTimeout(() => {
      dispatch({ type: 'next' })
    }, STEP_MS)
    return () => {
      window.clearTimeout(timer)
    }
  }, [state.playing, state.step])

  useEffect(() => {
    if (focusViewer.current) {
      focusViewer.current = false
      viewerRef.current?.focus()
    }
  })

  const step = demoSteps[state.step] ?? demoSteps[0]
  const made = artefactsAt(state.step)
  // The visitor's choice while it exists; otherwise the newest artefact.
  const shown = chosen && made.includes(chosen) ? chosen : made.at(-1)
  const current = demoStages.find((s) => s.id === step?.current)
  const ended = atEnd(state)
  const word = step?.word ?? 'Running'

  return (
    <div className="mx-auto max-w-6xl px-4 pt-12 pb-20 sm:pt-16">
      <p className="inline-flex rounded-full border border-border bg-muted px-3 py-1 text-sm" data-testid="demo-notice">
        {demoCopy.notice}
      </p>
      <Heading level={1} second={pageTitles.demo.second} className="mt-4 max-w-3xl text-4xl sm:text-5xl">
        {pageTitles.demo.title}
      </Heading>
      <p className="mt-4 max-w-2xl text-lg text-muted-foreground">{demoCopy.lead}</p>

      <div className={cn(panelClass, 'mt-10 flex flex-col gap-4 p-4 sm:flex-row sm:items-center sm:justify-between')} data-testid="demo-run-header">
        <div className="flex min-w-0 items-center gap-3">
          <SegmentIndicator n={demoStages.length} c={step?.completed ?? 0} word={word} size={40} />
          <div className="min-w-0 text-sm">
            <p className="flex flex-wrap items-center gap-2">
              <span className="font-semibold">{demoCopy.pipeline}</span>
              <RunWordBadge word={word} />
            </p>
            <p className="text-muted-foreground">
              {demoCopy.runName} · {demoCopy.approvalMode}
            </p>
            <p>
              <span className="text-muted-foreground">{demoCopy.currentStage}: </span>
              {current?.title ?? demoCopy.noStage}
            </p>
          </div>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {ended ? (
            <button type="button" className={buttonClasses('secondary')} onClick={() => { dispatch({ type: 'restart' }); }}>
              <RotateCcw aria-hidden="true" className="size-4" />
              {demoCopy.restart}
            </button>
          ) : (
            <>
              <button
                type="button"
                className={buttonClasses('primary')}
                disabled={!state.playing && !canAdvance(state)}
                onClick={() => { dispatch({ type: state.playing ? 'pause' : 'play' }); }}
              >
                {state.playing ? <Pause aria-hidden="true" className="size-4" /> : <Play aria-hidden="true" className="size-4" />}
                {state.playing ? demoCopy.pause : demoCopy.play}
              </button>
              <button type="button" className={buttonClasses('secondary')} disabled={!canAdvance(state)} onClick={() => { dispatch({ type: 'next' }); }}>
                <SkipForward aria-hidden="true" className="size-4" />
                {demoCopy.next}
              </button>
            </>
          )}
          <span className="text-sm text-muted-foreground tabular-nums">{demoCopy.stepOf(state.step + 1, LAST_STEP + 1)}</span>
        </div>
      </div>
      <p role="status" aria-live="polite" className="sr-only">
        {step?.summary}
      </p>
      {atGate(state) && <p className="mt-3 text-sm font-medium">{demoCopy.atGate}</p>}

      <div className="mt-6 grid gap-6 lg:grid-cols-[minmax(0,22rem)_minmax(0,1fr)]">
        <section aria-labelledby="demo-graph-heading">
          <h2 id="demo-graph-heading" className="label text-muted-foreground">
            {demoCopy.graph}
          </h2>
          <div className="mt-3">
            <DemoGraph views={stageViews(state.step)} />
          </div>
        </section>
        <div className="flex min-w-0 flex-col gap-6">
          {state.step >= GATE_STEP_INDEX && (
            <DemoGateCard
              decision={state.decision}
              onApprove={() => { dispatch({ type: 'approve' }); }}
              onReject={() => { dispatch({ type: 'reject' }); }}
              onOpen={() => {
                setChosen('application_pack')
                focusViewer.current = true
              }}
            />
          )}
          <section aria-labelledby="demo-timeline-heading">
            <h2 id="demo-timeline-heading" className="label text-muted-foreground">
              {demoCopy.timeline}
            </h2>
            <div className="mt-3">
              <DemoTimeline entries={timelineAt(state.step)} />
            </div>
          </section>
        </div>
      </div>

      <section aria-labelledby="demo-artefacts-heading" className="mt-10">
        <h2 id="demo-artefacts-heading" className="label text-muted-foreground">
          {demoCopy.artefacts}
        </h2>
        <p className="mt-1 text-sm text-muted-foreground">{demoCopy.artefactsHint}</p>
        <div className="mt-4">
          <DemoArtefacts made={made} shown={shown} onShow={setChosen} viewerRef={viewerRef} />
        </div>
      </section>

      {ended && (
        <section aria-labelledby="demo-end" className={cn(panelClass, 'mt-12 px-6 py-12 text-center sm:px-12')} data-testid="demo-end">
          <Heading id="demo-end" second={demoCopy.end.second} className="text-2xl sm:text-3xl">
            {demoCopy.end.title}
          </Heading>
          <div className="mt-8 flex flex-wrap justify-center gap-3">
            <Link to="/register" className={buttonClasses('primary', 'px-5')}>
              {demoCopy.end.getStarted}
            </Link>
            <SiteLink link={{ ...docsLink, label: demoCopy.end.docs }} className={buttonClasses('secondary', 'px-5')} />
          </div>
        </section>
      )}
    </div>
  )
}
