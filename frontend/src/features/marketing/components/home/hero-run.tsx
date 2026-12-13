import './hero-run.css'

import { Check, Hand } from 'lucide-react'
import { useEffect, useRef, type CSSProperties, type ReactNode } from 'react'

import { SegmentIndicator } from '../../../../components/brand/segment-indicator'
import type { RunWord } from '../../../../components/brand/segment-states'
import { panelClass } from '../../../../components/shared/panel-class'
import { cn } from '../../../../lib/utils'
import { GATE_STEP, heroRunCopy, jobApplicationStages, type JobStage } from '../../content/hero-run'

const STAGES = jobApplicationStages.length
/** The step at which the run is done (hero-run.css: one past the last stage). */
const END_STEP = STAGES + 1

type Vars = CSSProperties & Record<`--${string}`, number>

/** The header's indicator frame for each step (§4.126 with n = 8): what the run word and completed count are then. */
function frameFor(step: number): { word: RunWord; c: number } {
  if (step >= END_STEP) {
    return { word: 'Done', c: STAGES }
  }
  if (step === GATE_STEP) {
    return { word: 'Waiting for you', c: step - 1 }
  }
  return { word: 'Running', c: Math.max(0, step - 1) }
}

/** Children stacked in one grid cell (only one is visible at a time), so a state change never shifts the layout. */
function Stack({ children, className }: { children: ReactNode; className?: string }) {
  return <span className={cn('grid [&>*]:col-start-1 [&>*]:row-start-1', className)}>{children}</span>
}

function StateLabel({ show, children, className }: { show: 'pending' | 'current' | 'done'; children: ReactNode; className?: string }) {
  return (
    <span data-hero-show={show} className={cn('inline-flex items-center justify-end gap-1.5 whitespace-nowrap', className)}>
      {children}
    </span>
  )
}

/** One stage: a segment bar (pending faded ink, current signal, done ink), its title, who does it and its state. */
function HeroStage({ stage, index }: { stage: JobStage; index: number }) {
  const gate = stage.kind === 'gate'
  return (
    <div
      data-hero-stage={stage.id}
      style={{ '--i': index } as Vars}
      className={cn('relative flex items-center gap-3 rounded-lg border bg-background px-3 py-2 text-xs', gate ? 'border-signal/60' : 'border-border')}
    >
      <span data-hero-show="current" className="pointer-events-none absolute -inset-px rounded-lg border-2 border-signal" />
      <Stack className="h-7 w-1 shrink-0">
        {/* hero-run.css sets each layer's opacity, so the pending fade is in the colour. */}
        <span data-hero-show="pending" className="rounded-full bg-foreground/30" />
        <span data-hero-show="current" className="rounded-full bg-signal" />
        <span data-hero-show="done" className="rounded-full bg-foreground" />
      </Stack>
      <span className="min-w-0 flex-1">
        <span className={cn('block truncate font-medium', gate && 'text-sm')}>{stage.title}</span>
        <span className="block truncate text-muted-foreground">{stage.by}</span>
      </span>
      {gate ? (
        <Stack className="shrink-0 justify-items-end">
          <StateLabel show="pending" className="text-muted-foreground">
            {heroRunCopy.gate.pending}
          </StateLabel>
          <StateLabel show="current">
            <span className="inline-flex items-center gap-1 rounded-full bg-signal px-2 py-0.5 font-medium text-primary-foreground">
              <Hand className="size-3.5" />
              {heroRunCopy.gate.waiting}
            </span>
            <span data-hero-approve="" className="inline-flex h-7 items-center rounded-md bg-primary px-2.5 font-medium text-primary-foreground ring-2 ring-signal/50 ring-offset-1 ring-offset-background">
              {heroRunCopy.approve}
            </span>
          </StateLabel>
          <StateLabel show="done">
            <Check className="size-3.5 text-success" />
            {heroRunCopy.gate.approved}
          </StateLabel>
        </Stack>
      ) : (
        <Stack className="shrink-0 justify-items-end">
          <StateLabel show="pending" className="text-muted-foreground">
            {heroRunCopy.states.pending}
          </StateLabel>
          <StateLabel show="current">
            <span className="segment-pulse size-1.5 rounded-full bg-signal" />
            {heroRunCopy.states.running}
          </StateLabel>
          <StateLabel show="done">
            <Check className="size-3.5 text-success" />
            {heroRunCopy.states.done}
          </StateLabel>
        </Stack>
      )}
    </div>
  )
}

/** The edge between two stages; the edges into and out of the gate are drawn with a gap (FR-556's gate motif). */
function Edge({ gap }: { gap: boolean }) {
  return (
    <span className="flex h-3 justify-start pl-[1.1rem]">
      {gap ? (
        <span className="flex h-full flex-col justify-between">
          <span className="h-0.5 w-px bg-border" />
          <span className="h-0.5 w-px bg-border" />
        </span>
      ) : (
        <span className="h-full w-px bg-border" />
      )}
    </span>
  )
}

/**
 * Sets `data-paused` on the element while it is out of the viewport or the tab is hidden, which pauses the CSS run
 * (hero-run.css). Without IntersectionObserver (old browsers, jsdom) only the tab's visibility counts.
 */
export function usePauseWhenHidden<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  useEffect(() => {
    const el = ref.current
    if (!el) {
      return undefined
    }
    let offscreen = false
    const update = () => {
      if (offscreen || document.visibilityState === 'hidden') {
        el.setAttribute('data-paused', '')
      } else {
        el.removeAttribute('data-paused')
      }
    }
    let observer: IntersectionObserver | undefined
    if (typeof IntersectionObserver === 'function') {
      observer = new IntersectionObserver((entries) => {
        offscreen = entries.every((entry) => !entry.isIntersecting)
        update()
      })
      observer.observe(el)
    }
    document.addEventListener('visibilitychange', update)
    update()
    return () => {
      observer?.disconnect()
      document.removeEventListener('visibilitychange', update)
    }
  }, [])
  return ref
}

/**
 * FR-559 (D-1.0.0-97): the hero's sample job-application run, a static graph with the pack's stage titles and its
 * agents as roles. The motion is CSS only (hero-run.css): stages light in order, the run stops at "Review and send it
 * yourself" with Waiting for you and Approve, holds, approves and finishes, in a 12 s loop that starts after the h1
 * paints and pauses off-screen or in a hidden tab. Under reduced motion it is a static frame waiting at the gate.
 * The drawing is one image to assistive tech, named by FR-559's label; it holds no link or control. Drawn in the dark
 * product theme in both site themes (§7.3).
 */
export function HeroRun({ className }: { className?: string }) {
  const ref = usePauseWhenHidden<HTMLDivElement>()
  return (
    <div role="img" aria-label={heroRunCopy.label} className={className} data-testid="hero-run">
      <div
        ref={ref}
        aria-hidden="true"
        inert
        data-theme-scope="dark"
        style={{ '--gate': GATE_STEP, '--end': END_STEP } as Vars}
        className={cn('hero-run dark', panelClass, 'overflow-hidden text-left text-foreground shadow-lg select-none')}
      >
        <div data-hero-header="" className="flex items-center justify-between gap-3 border-b border-border bg-muted px-4 py-3 text-xs">
          <span className="flex min-w-0 items-center gap-2.5">
            <Stack className="shrink-0">
              {Array.from({ length: END_STEP + 1 }, (_, k) => {
                const { word, c } = frameFor(k)
                return (
                  <span key={k} data-hero-frame={k} style={{ '--k': k } as Vars}>
                    <SegmentIndicator n={STAGES} c={c} word={word} size={24} decorative />
                  </span>
                )
              })}
            </Stack>
            <span className="min-w-0">
              <span className="block truncate font-medium">{heroRunCopy.pipeline}</span>
              <span className="block truncate text-muted-foreground">{heroRunCopy.run}</span>
            </span>
          </span>
          <Stack className="shrink-0 justify-items-end font-medium">
            <span data-hero-word="running" className="inline-flex items-center gap-1.5">
              <span className="segment-pulse size-1.5 rounded-full bg-signal" />
              {heroRunCopy.runWords.running}
            </span>
            <span data-hero-word="waiting" className="inline-flex items-center gap-1 text-signal">
              <Hand className="size-3.5" />
              {heroRunCopy.runWords.waiting}
            </span>
            <span data-hero-word="done" className="inline-flex items-center gap-1">
              <Check className="size-3.5 text-success" />
              {heroRunCopy.runWords.done}
            </span>
          </Stack>
        </div>
        <ol className="flex flex-col p-4">
          {jobApplicationStages.map((stage, i) => (
            <li key={stage.id}>
              {i > 0 && <Edge gap={stage.kind === 'gate' || jobApplicationStages[i - 1]?.kind === 'gate'} />}
              <HeroStage stage={stage} index={i + 1} />
            </li>
          ))}
        </ol>
      </div>
    </div>
  )
}
