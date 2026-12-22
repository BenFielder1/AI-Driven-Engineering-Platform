import { Link } from '../../lib/navigation'
import { Check, ChevronLeft, ChevronRight } from 'lucide-react'
import { useRef, type KeyboardEvent } from 'react'

import { buttonClasses } from '../../components/ui/button-classes'
import { cn } from '../../lib/utils'
import { stageRoute, type Phase } from '../shell/nav-config'
import type { StageStatus } from '../shell/stage-states'
import { stageTitle, useSdlcStages, type SdlcStage } from './sdlc-stages'
import { adjacentStages } from './stage-nav'

const stateText = { done: 'done', current: 'current stage', upcoming: 'upcoming' } as const

/**
 * FR-308: the stepper's stages in the SDLC definition's order, with its titles. `statuses` (from the project state)
 * gives each stage's state and needs-action count, and whether Analysis is a stage on this version; a stage the
 * statuses don't list is upcoming.
 */
export function stepperStages(
  definitionStages: readonly SdlcStage[],
  statuses: readonly StageStatus[],
): (StageStatus & { title: string })[] {
  const byStage = new Map(statuses.map((s) => [s.stage, s]))
  const analysis = byStage.has('analysis')
  return definitionStages
    .filter((d) => analysis || d.stage !== 'analysis')
    .map((d) => ({ ...(byStage.get(d.stage) ?? { stage: d.stage, state: 'upcoming' as const, needsAction: 0 }), title: d.title }))
}

/**
 * FR-54 horizontal stage stepper: the six stages (seven with Analysis on a version whose stack is inferred or recommended, §4.27) with the sidebar's states (done ✓, current with a pulsing dot,
 * upcoming muted, needs-action count). Every stage is a link (later stages stay navigable); Left/Right, Home and End
 * move between them. FR-584: the sidebar item is the page's only `aria-current="page"`, so the stepper marks its one
 * current stage `aria-current="step"`: the stage on screen, or the project's current stage on other project pages. The
 * project's current stage always says so in its accessible name ("current stage").
 */
export function StageStepper({
  projectId,
  stages: statuses,
  viewing,
  className,
}: {
  projectId: string
  /** Each stage's state; the list, order and titles come from the SDLC definition (FR-308). */
  stages: readonly StageStatus[]
  /** The stage page on screen, if any. */
  viewing?: Phase
  className?: string
}) {
  const links = useRef<(HTMLAnchorElement | null)[]>([])
  const stages = stepperStages(useSdlcStages(), statuses)

  function onKeyDown(event: KeyboardEvent<HTMLOListElement>) {
    const index = links.current.findIndex((el) => el === document.activeElement)
    if (index < 0) {
      return
    }
    const last = stages.length - 1
    const target =
      event.key === 'ArrowRight'
        ? Math.min(last, index + 1)
        : event.key === 'ArrowLeft'
          ? Math.max(0, index - 1)
          : event.key === 'Home'
            ? 0
            : event.key === 'End'
              ? last
              : null
    if (target !== null) {
      event.preventDefault()
      links.current[target]?.focus()
    }
  }

  return (
    <nav aria-label="Lifecycle stages" className={cn('min-w-0 overflow-x-auto', className)}>
      <ol onKeyDown={onKeyDown} className="flex min-w-max items-center gap-1 py-1" data-testid="stage-stepper">
        {stages.map((s, i) => {
          const isViewing = s.stage === viewing
          const isStep = viewing === undefined ? s.state === 'current' : isViewing
          const ariaCurrent = isStep ? 'step' : undefined
          return (
            <li key={s.stage} className="flex items-center gap-1" data-stage-state={s.state}>
              {i > 0 && (
                <span
                  aria-hidden
                  className={cn('h-px w-3 sm:w-6', s.state === 'upcoming' ? 'bg-border' : 'bg-primary/60')}
                />
              )}
              <Link
                ref={(el) => {
                  links.current[i] = el
                }}
                to={stageRoute[s.stage]}
                params={{ projectId }}
                aria-current={ariaCurrent}
                className={cn(
                  'group relative flex min-h-11 items-center gap-2 rounded-lg border px-3 text-sm whitespace-nowrap transition-colors',
                  'outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50',
                  s.state === 'current' && 'border-primary/60 bg-primary/10 font-medium text-foreground',
                  s.state === 'done' && 'border-border/60 bg-card text-foreground hover:bg-accent',
                  s.state === 'upcoming' && 'border-dashed border-border/60 text-muted-foreground hover:text-foreground',
                  isViewing && 'ring-2 ring-primary/50',
                )}
              >
                <span
                  aria-hidden
                  className={cn(
                    'flex size-5 shrink-0 items-center justify-center rounded-full font-mono text-xs',
                    s.state === 'done' && 'bg-success/20 text-success',
                    s.state === 'current' && 'bg-primary text-primary-foreground',
                    s.state === 'upcoming' && 'bg-muted text-muted-foreground',
                  )}
                >
                  {s.state === 'done' ? (
                    <Check className="size-3" />
                  ) : s.state === 'current' ? (
                    <span className="size-2 rounded-full bg-background" />
                  ) : (
                    i + 1
                  )}
                </span>
                {s.title}
                <span className="sr-only">
                  {' '}
                  ({stateText[s.state]}
                  {s.needsAction > 0 ? `, ${String(s.needsAction)} awaiting action` : ''})
                </span>
                {s.needsAction > 0 && (
                  <span
                    aria-hidden
                    data-testid="stepper-needs-action"
                    className="flex h-5 min-w-5 items-center justify-center rounded-full bg-warning px-1.5 font-mono text-xs leading-none font-semibold text-warning-foreground"
                  >
                    {s.needsAction}
                  </span>
                )}
              </Link>
            </li>
          )
        })}
      </ol>
    </nav>
  )
}

/**
 * FR-54 "Previous stage" / "Next stage": move between stage pages, relative to the stage on screen (or the project's
 * current stage on other project pages), in the SDLC definition's order (FR-308). Disabled at either end.
 */
export function StageNavButtons({ projectId, from, analysis = false }: { projectId: string; from: Phase; analysis?: boolean }) {
  const stages = useSdlcStages()
  const { previous, next } = adjacentStages(from, { analysis, stages })
  const base = buttonClasses('secondary', 'min-h-11 px-3')
  return (
    <div className="flex shrink-0 items-center gap-2">
      {previous ? (
        <Link to={stageRoute[previous]} params={{ projectId }} className={base}>
          <ChevronLeft className="size-4" aria-hidden />
          <span className="max-sm:sr-only">Previous stage</span>
          <span className="sr-only">: {stageTitle(stages, previous)}</span>
        </Link>
      ) : (
        <button type="button" disabled className={base}>
          <ChevronLeft className="size-4" aria-hidden />
          <span className="max-sm:sr-only">Previous stage</span>
        </button>
      )}
      {next ? (
        <Link to={stageRoute[next]} params={{ projectId }} className={base}>
          <span className="max-sm:sr-only">Next stage</span>
          <span className="sr-only">: {stageTitle(stages, next)}</span>
          <ChevronRight className="size-4" aria-hidden />
        </Link>
      ) : (
        <button type="button" disabled className={base}>
          <span className="max-sm:sr-only">Next stage</span>
          <ChevronRight className="size-4" aria-hidden />
        </button>
      )}
    </div>
  )
}
