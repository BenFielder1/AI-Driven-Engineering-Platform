import { screen, waitFor } from '@testing-library/react'
import { expect } from 'vitest'

import { nextId } from '../mocks/handlers/auth'
import { seedProject, type StoredProject } from '../mocks/handlers/projects'
import type { FakeLiveHub } from '../test/fake-live'

/**
 * FR-446, FR-447: the engine run pages live on engine projects (`/engine/:id/runs[/:runId[/replay]]`); the SDLC
 * Pipeline tab is gone. Tests of the engine UI render these routes with an engine project bound to the pack whose
 * pipelines they exercise (the pack's slug is its pipelines' `packId`).
 */
export function seedEngineProject(packId: string, overrides: NonNullable<Parameters<typeof seedProject>[0]> = {}): StoredProject {
  return seedProject({
    name: 'P',
    kind: 'engine',
    pack: { id: nextId(), kind: 'official', slug: packId, title: packId },
    ...overrides,
  })
}

/** The Runs page (the newest run), or one run's page. */
export const runsPath = (projectId: string, runId?: string) =>
  runId === undefined ? `/engine/${projectId}/runs` : `/engine/${projectId}/runs/${runId}`

/** One run's replay. */
export const replayPath = (projectId: string, runId: string) => `/engine/${projectId}/runs/${runId}/replay`

/** The Runs page's h2 is there, and its runs have loaded (the run sections, or the empty or error state, are on screen). */
export async function waitForRuns() {
  await screen.findByRole('heading', { level: 2, name: 'Runs' })
  await waitFor(() => {
    expect(screen.queryByText('Loading runs…')).not.toBeInTheDocument()
  })
}

/** Route tests load the /engine/:id route tree on their first render, which is slow on a cold transform. */
export const ROUTE_TESTS = { timeout: 40_000 } as const

/** How often the newest live connection joined `projectId`'s group (0 when none was opened). The shell header joins the
 * engine project's group on `/engine/:id` (FR-445), once per page. */
export function liveJoins(live: FakeLiveHub, projectId: string): number {
  return live.connections.at(-1)?.joined(projectId) ?? 0
}
