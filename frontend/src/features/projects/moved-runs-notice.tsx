import { X } from 'lucide-react'
import { useState } from 'react'

import { Alert } from '../../components/ui/alert'
import { Link } from '../../lib/navigation'
import type { Project } from './projects-api'

/** FR-447: dismissing the notice stores `"1"` under this key plus the project id (per browser). */
export const MOVED_RUNS_DISMISSED_KEY = 'tevrin.project.moved-runs-dismissed'

const storageKey = (projectId: string) => `${MOVED_RUNS_DISMISSED_KEY}.${projectId}`

function readDismissed(projectId: string): boolean {
  try {
    return globalThis.localStorage.getItem(storageKey(projectId)) === '1'
  } catch {
    return false
  }
}

function storeDismissed(projectId: string): void {
  try {
    globalThis.localStorage.setItem(storageKey(projectId), '1')
  } catch {
    // Without storage the notice stays dismissed for this page only.
  }
}

/**
 * FR-447, §4.102: an SDLC project whose coach, careers, studio, forecasting or markets runs were moved into engine
 * projects says so on its Overview, linking to each (`ProjectDto.movedTo`: the ones the viewer can see). Dismissible,
 * per project.
 */
export function MovedRunsNotice({ projectId, movedTo }: { projectId: string; movedTo: Project['movedTo'] }) {
  const [dismissed, setDismissed] = useState(() => readDismissed(projectId))

  if (dismissed || movedTo.length === 0) {
    return null
  }
  return (
    <section aria-labelledby="moved-runs-title" data-testid="moved-runs-notice">
      <Alert tone="info">
        <div className="flex items-start justify-between gap-3">
          <div className="min-w-0">
            <h2 id="moved-runs-title" className="text-sm font-semibold">
              This build project&apos;s other pipeline runs have moved
            </h2>
            <p className="mt-1">
              Runs of packs other than the software lifecycle now live in their own engine projects, with the same members,
              runs, schedules and webhooks:
            </p>
            <ul className="mt-2 flex flex-col gap-1">
              {movedTo.map((p) => (
                <li key={p.id}>
                  <Link to="/engine/$id" params={{ id: p.id }} className="font-medium underline">
                    {p.name}
                  </Link>
                </li>
              ))}
            </ul>
          </div>
          <button
            type="button"
            aria-label="Dismiss the notice about moved runs"
            className="flex size-9 shrink-0 items-center justify-center rounded-md hover:bg-accent/60 focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none"
            onClick={() => {
              storeDismissed(projectId)
              setDismissed(true)
            }}
          >
            <X className="size-4" aria-hidden />
          </button>
        </div>
      </Alert>
    </section>
  )
}
