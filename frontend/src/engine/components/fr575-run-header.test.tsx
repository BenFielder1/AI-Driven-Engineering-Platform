import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { graphFromDefinition } from '../../mocks/handlers/pipeline-graph'
import { fixtureReviewDefinition } from '../../mocks/handlers/pipeline-definitions'
import { seedFixtureRun } from '../../mocks/handlers/pipeline-seeds'
import { renderRoute } from '../../test/render'
import type { RunStage } from '../api/types'
import { ROUTE_TESTS, runsPath, seedEngineProject, waitForRuns } from '../engine-routes.test-utils'
import { runElapsedMs, runProgress } from './run-summary'

const stage = (id: string, state: RunStage['state']) => ({ id, state }) as RunStage
const faviconHref = () => document.head.querySelector('link[rel~="icon"][type="image/svg+xml"]')?.getAttribute('href')

describe('FR-575: the run header', () => {
  it('FR575_progress: n is the graph’s top-level stage nodes, c those completed or skipped', () => {
    const graph = graphFromDefinition(fixtureReviewDefinition)
    expect(runProgress(graph, [stage('draft', 'completed'), stage('check', 'skipped'), stage('summarise', 'active')])).toEqual({ n: 3, c: 2 })
    expect(runProgress(undefined, [stage('draft', 'completed')])).toEqual({ n: undefined, c: 0 })
  })

  it('FR575_elapsed: start to completion, or to now while live', () => {
    expect(runElapsedMs({ startedAt: '2026-12-01T10:00:00Z', completedAt: '2026-12-01T10:05:00Z' }, 0)).toBe(300_000)
    expect(runElapsedMs({ startedAt: '2026-12-01T10:00:00Z', completedAt: null }, Date.parse('2026-12-01T10:01:00Z'))).toBe(60_000)
  })
})

describe('FR-575, FR-553, FR-567 on the run page', ROUTE_TESTS, () => {
  it('FR575_header: sticky, with the status, the indicator, the current stage, elapsed, and the run controls', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    await renderRoute(runsPath(project.id))
    await waitForRuns()
    const header = await screen.findByRole('region', { name: 'Run' })
    // Sticky from the lg breakpoint only (on small screens it would cover the page).
    expect(header).toHaveClass('lg:sticky')
    const summary = within(header).getByTestId('run-summary')
    expect(within(summary).getByText('Waiting for you')).toBeInTheDocument()
    expect(await within(summary).findByRole('img', { name: 'Run 2 of 3 stages done, waiting for you' })).toBeInTheDocument()
    expect(within(summary).getByText('Current stage')).toBeInTheDocument()
    expect(within(summary).getByTestId('run-elapsed')).not.toBeEmptyDOMElement()
    expect(within(header).getByRole('link', { name: 'Replay this run' })).toBeInTheDocument()
  })

  it('FR553_run_page_tab_icon: a run waiting on a gate the viewer can decide shows the waiting icon', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    const { unmount } = await renderRoute(runsPath(project.id))
    await waitForRuns()
    await waitFor(() => {
      expect(faviconHref()).toBe('/brand/favicon-waiting.svg')
    })
    unmount()
    expect(faviconHref()).not.toBe('/brand/favicon-waiting.svg')
  })

  it('FR567_run_gate_card: the pending gate says what it decides on, what each choice does, and has a Why panel', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    await renderRoute(runsPath(project.id))
    await waitForRuns()
    const card = await screen.findByTestId('run-gate')
    expect(within(card).getByTestId('gate-decides')).toHaveTextContent('Decides on Check report')
    expect(await within(card).findByText('Approve starts “Summarise”.')).toBeInTheDocument()
    expect(within(card).getByText('Reject ends the run as rejected.')).toBeInTheDocument()
    expect(within(card).getByRole('button', { name: /^Why/ })).toHaveAttribute('aria-expanded', 'false')
  })
})
