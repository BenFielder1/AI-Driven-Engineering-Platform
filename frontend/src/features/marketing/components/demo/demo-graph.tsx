import { Check, Hand } from 'lucide-react'

import { cn } from '../../../../lib/utils'
import { demoCopy, demoStages } from '../../content/demo-run'
import type { StageView } from './demo-replay'

const words: Record<StageView, string> = {
  pending: demoCopy.stageWords.pending,
  running: demoCopy.stageWords.running,
  waiting: demoCopy.stageWords.waiting,
  done: demoCopy.stageWords.done,
  approved: demoCopy.stageWords.approved,
}

/** A stage's state: a dot or icon plus its word (§4.127), never colour alone. "Waiting for you" is the filled style. */
function StageWord({ view }: { view: StageView }) {
  if (view === 'waiting') {
    return (
      <span className="inline-flex items-center gap-1 rounded-full bg-signal px-2 py-0.5 text-xs font-medium text-primary-foreground">
        <Hand aria-hidden="true" className="size-3.5" />
        {words.waiting}
      </span>
    )
  }
  return (
    <span className={cn('inline-flex items-center gap-1.5 text-xs', view === 'pending' ? 'text-muted-foreground' : 'font-medium')}>
      {view === 'done' || view === 'approved' ? (
        <Check aria-hidden="true" className="size-3.5 text-success" />
      ) : (
        <span aria-hidden="true" className={cn('size-1.5 rounded-full', view === 'running' ? 'segment-pulse bg-signal' : 'bg-muted-foreground')} />
      )}
      {words[view]}
    </span>
  )
}

/**
 * FR-561: the static run graph of the job-application pipeline (no graph library): each stage with who does it and its
 * state, drawn with the segment states (pending faded, current signal, done ink). The edges into and out of the gate
 * have a gap (FR-556). The current stage has `aria-current="step"`.
 */
export function DemoGraph({ views }: { views: readonly StageView[] }) {
  return (
    <ol className="flex flex-col" data-testid="demo-graph">
      {demoStages.map((stage, i) => {
        const view = views[i] ?? 'pending'
        const current = view === 'running' || view === 'waiting'
        const gap = stage.kind === 'gate' || demoStages[i - 1]?.kind === 'gate'
        return (
          <li key={stage.id} aria-current={current ? 'step' : undefined} data-stage={stage.id} data-state={view}>
            {i > 0 && (
              <span aria-hidden="true" className="flex h-3 pl-[1.1rem]">
                {gap ? (
                  <span className="flex h-full flex-col justify-between">
                    <span className="h-0.5 w-px bg-border" />
                    <span className="h-0.5 w-px bg-border" />
                  </span>
                ) : (
                  <span className="h-full w-px bg-border" />
                )}
              </span>
            )}
            <div
              className={cn(
                'flex items-center gap-3 rounded-lg border bg-card px-3 py-2 text-sm',
                current ? 'border-signal ring-1 ring-signal' : 'border-border',
              )}
            >
              <span
                aria-hidden="true"
                className={cn(
                  'h-8 w-1 shrink-0 rounded-full',
                  view === 'pending' ? 'bg-foreground/25' : current ? 'bg-signal' : 'bg-foreground',
                )}
              />
              <span className="min-w-0 flex-1">
                <span className="block font-medium">{stage.title}</span>
                <span className="block text-xs text-muted-foreground">{stage.by}</span>
              </span>
              <StageWord view={view} />
            </div>
          </li>
        )
      })}
    </ol>
  )
}
