import { lazy, Suspense, type Ref } from 'react'

import { panelClass } from '../../../../components/shared/panel-class'
import { cn } from '../../../../lib/utils'
import { demoArtefacts, demoCopy, timelineKindLabels, type DemoArtefactKey, type DemoTimelineEntry } from '../../content/demo-run'

/**
 * The app's Markdown renderer (FR-21), loaded only when the application pack is opened, so react-markdown stays out
 * of `/demo`'s first load (FR-561's 250 KB budget).
 */
const MarkdownView = lazy(() => import('../../../../engine/markdown/markdown-view').then((m) => ({ default: m.MarkdownView })))

/** FR-561: the timeline, oldest first: each entry's time, its kind as a label, and what happened. */
export function DemoTimeline({ entries }: { entries: readonly DemoTimelineEntry[] }) {
  return (
    <ol className="flex flex-col divide-y divide-border text-sm" data-testid="demo-timeline">
      {entries.map((entry, i) => (
        <li key={`${String(i)}-${entry.text}`} className="grid grid-cols-[3rem_5rem_minmax(0,1fr)] items-baseline gap-2 py-2">
          <span className="font-mono text-xs text-muted-foreground tabular-nums">{entry.at}</span>
          <span className="label text-muted-foreground">{timelineKindLabels[entry.kind]}</span>
          <span>{entry.text}</span>
        </li>
      ))}
    </ol>
  )
}

/**
 * FR-561: the artefacts the run has made so far, opened as the app shows them: JSON as a scrolling, focusable monospace
 * block, and the application pack as rendered Markdown.
 */
export function DemoArtefacts({
  made,
  shown,
  onShow,
  viewerRef,
}: {
  made: readonly DemoArtefactKey[]
  shown: DemoArtefactKey | undefined
  onShow: (key: DemoArtefactKey) => void
  viewerRef?: Ref<HTMLHeadingElement>
}) {
  const artefact = shown ? demoArtefacts[shown] : undefined
  const label = artefact ? `${artefact.title} ${demoCopy.version}` : ''
  return (
    <div className="grid gap-4 lg:grid-cols-[14rem_minmax(0,1fr)]">
      <ul className="flex flex-wrap gap-2 lg:flex-col" aria-label={demoCopy.artefacts}>
        {made.map((key) => (
          <li key={key}>
            <button
              type="button"
              aria-pressed={key === shown}
              onClick={() => {
                onShow(key)
              }}
              className={cn(
                'inline-flex min-h-9 w-full items-center justify-between gap-2 rounded-lg border px-3 text-left text-sm',
                key === shown ? 'border-signal bg-signal/10 font-medium' : 'border-border hover:bg-accent',
              )}
            >
              {demoArtefacts[key].title}
              <span className="font-mono text-xs text-muted-foreground">{demoCopy.version}</span>
            </button>
          </li>
        ))}
      </ul>
      <div className={cn(panelClass, 'min-w-0 p-4')} data-testid="demo-artefact-viewer">
        {artefact ? (
          <>
            <h3 ref={viewerRef} tabIndex={-1} className="text-base font-semibold outline-none">
              {label}
            </h3>
            <p className="mt-1 text-sm text-muted-foreground">
              {demoCopy.by}: {artefact.by}
            </p>
            <div className="mt-3">
              {artefact.format === 'json' ? (
                <pre
                  role="group"
                  tabIndex={0}
                  aria-label={`${label} (JSON)`}
                  className="max-h-[32rem] overflow-auto rounded-lg border border-border/60 bg-muted p-3 font-mono text-xs"
                >
                  {JSON.stringify(artefact.content, null, 2)}
                </pre>
              ) : (
                <Suspense fallback={<p className="text-sm text-muted-foreground">{demoCopy.openingPack}</p>}>
                  <MarkdownView content={artefact.content} label={label} />
                </Suspense>
              )}
            </div>
          </>
        ) : (
          <p className="text-sm text-muted-foreground">{demoCopy.noArtefact}</p>
        )}
      </div>
    </div>
  )
}
