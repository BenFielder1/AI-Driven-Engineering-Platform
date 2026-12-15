import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { delay, http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { signInAs } from '../../mocks/handlers/auth'
import { fixtureReviewDefinition } from '../../mocks/handlers/pipeline-definitions'
import { pinDefinitionGraph } from '../../mocks/handlers/pipeline-graph'
import { seedFixtureRun } from '../../mocks/handlers/pipeline-seeds'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { liveJoins, ROUTE_TESTS, runsPath, seedEngineProject, waitForRuns } from '../engine-routes.test-utils'
import { GRAPH_VIEW_STORAGE_KEY } from './run-graph'

const graphRoute = '*/api/pipelines/:pipelineId/definitions/:hash/graph'
const region = (name: string) => screen.getByRole('region', { name })

async function openRuns(projectId: string) {
  const utils = await renderRoute(runsPath(projectId))
  await waitForRuns()
  return { ...utils, user: userEvent.setup() }
}

/** The run graph's List view, once its nodes have their run data. */
async function openList(user: ReturnType<typeof userEvent.setup>) {
  const graph = await screen.findByRole('region', { name: 'Run graph' })
  await user.click(within(graph).getByRole('button', { name: 'List' }))
  const list = await within(graph).findByRole('list', { name: 'Run graph, in order' })
  // FR-565 (§4.127): an active stage reads "Running".
  await within(list).findByRole('button', { name: /^Summarise, .*Running/ })
  return list
}

const states = (list: HTMLElement) =>
  within(list)
    .getAllByRole('listitem')
    .map((li) => li.getAttribute('data-node-id'))

describe('FR-450: the run graph on the Runs page', ROUTE_TESTS, () => {
  it('FR450_graph_renders: the canvas draws every node of the run\'s pinned definition with its state', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    await openRuns(project.id)

    const canvas = await screen.findByTestId('run-graph-canvas')
    expect(canvas).toHaveAttribute('role', 'group')
    expect(canvas).toHaveAccessibleName('Run graph')
    await waitFor(() => {
      expect(within(canvas).getByText('Summarise')).toBeInTheDocument()
    })
    for (const title of ['Draft', 'Check', 'Published']) {
      expect(within(canvas).getByText(title)).toBeInTheDocument()
    }
    const summarise = within(canvas).getByRole('button', { name: /^Summarise, / , hidden: true })
    // FR-565 (§4.127): Running and Done (were Active and Completed).
    // FR-556, FR-565: the stage's gate reads with its §4.127 word (was "gate pending: …", warning-toned).
    expect(summarise).toHaveAccessibleName(/Running, Entered once, gate .+: Waiting for /)
    expect(within(summarise).getByTestId('node-gate')).toHaveTextContent(/Waiting for /)
    expect(within(canvas).getByRole('button', { name: /^Draft, Agent · drafter, Done/, hidden: true })).toBeInTheDocument()
  })

  it('FR450_same_data_as_stage_table: the list names the stage table\'s stages with the same states, in layout order', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    const { user } = await openRuns(project.id)
    const list = await openList(user)

    expect(states(list)).toEqual(['draft', 'check', 'summarise', 'published'])
    const table = await within(region('Stages')).findByRole('table')
    const rows = within(table).getAllByRole('row').slice(1)
    const tableStates = rows.map((r) => `${within(r).getByRole('rowheader').textContent}: ${r.getAttribute('data-state') ?? ''}`)
    expect(tableStates).toEqual(['Draft: completed', 'Check: completed', 'Summarise: active'])
    // FR-565 (§4.127): stage words are Done and Running.
    for (const [title, state] of [['Draft', 'Done'], ['Check', 'Done'], ['Summarise', 'Running']] as const) {
      expect(within(list).getByRole('button', { name: new RegExp(`^${title}, Agent · \\w+, ${state}`) })).toBeInTheDocument()
    }
    // The pending gate shows as a badge on the stage it guards.
    // FR-556, FR-565: with its gate's §4.127 word (was "Gate pending: …").
    expect(within(list).getByRole('button', { name: /^Summarise,/ })).toHaveTextContent(/Gate: .+Waiting for /)
  })

  // FR-565 (§4.127): the word is "Not started" (it was "Pending").
  it('FR450_pending_word: a stage not yet entered reads "Not started", the same word as the stage table', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    const stored = seedFixtureRun(project)
    const summarise = stored.stages[2]
    if (!summarise) {
      throw new Error('no stage')
    }
    Object.assign(summarise, { state: 'pending', iterations: 0, enteredAt: null })
    const { user } = await openRuns(project.id)
    const graph = await screen.findByRole('region', { name: 'Run graph' })
    await user.click(within(graph).getByRole('button', { name: 'List' }))
    const list = await within(graph).findByRole('list', { name: 'Run graph, in order' })
    const node = await within(list).findByRole('button', { name: /^Summarise, Agent · summariser, Not started/ })
    expect(within(node).getByText('Not started')).toBeInTheDocument()
    const row = within(await within(region('Stages')).findByRole('table')).getByRole('rowheader', { name: 'Summarise' }).closest('tr')
    expect(row).toHaveTextContent('Not started')
  })

  it('FR450_list_keyboard: every stage is a button; Enter picks it, focusing its newest timeline entry and opening its artifact', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    const { user } = await openRuns(project.id)
    const list = await openList(user)
    await within(region('Timeline')).findByText('Entered Draft')

    const draft = within(list).getByRole('button', { name: /^Draft,/ })
    draft.focus()
    await user.keyboard('{Enter}')
    expect(draft).toHaveAttribute('aria-pressed', 'true')
    await waitFor(() => {
      expect(document.activeElement).toHaveAttribute('data-stage-id', 'draft')
    })
    const picked = within(region('Timeline')).getAllByRole('listitem').filter((li) => li.getAttribute('data-picked') === 'true')
    expect(picked.length).toBeGreaterThan(0)
    expect(picked.every((li) => li.getAttribute('data-stage-id') === 'draft')).toBe(true)
    expect(within(region('Artifacts')).getByRole('button', { name: /Draft/, current: true })).toBeInTheDocument()

    // Space on another stage picks it too.
    const check = within(list).getByRole('button', { name: /^Check,/ })
    check.focus()
    await user.keyboard(' ')
    await waitFor(() => {
      expect(document.activeElement).toHaveAttribute('data-stage-id', 'check')
    })
    expect(within(region('Artifacts')).getByRole('button', { name: /Check report/, current: true })).toBeInTheDocument()
  })

  it('FR450_live: a live stage update changes the node\'s state', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    const stored = seedFixtureRun(project)
    const { user, live } = await openRuns(project.id)
    const list = await openList(user)
    await waitFor(() => {
      expect(liveJoins(live, project.id)).toBe(1)
    })

    const summarise = stored.stages[2]
    if (!summarise) {
      throw new Error('no stage')
    }
    Object.assign(summarise, { state: 'completed', exitedAt: '2026-12-01T10:00:00.000Z' })
    live.latest.emitPipeline({ type: 'stageUpdated', stage: { ...summarise } })
    await waitFor(() => {
      // FR-565 (§4.127): completed reads "Done".
      expect(within(list).getByRole('button', { name: /^Summarise,/ })).toHaveAccessibleName(/Done/)
    })
  })

  it('FR450_view_remembered: Graph or List is kept per browser', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    const { user, unmount } = await openRuns(project.id)
    await openList(user)
    expect(localStorage.getItem(GRAPH_VIEW_STORAGE_KEY)).toBe('list')
    unmount()

    await openRuns(project.id)
    const graph = await screen.findByRole('region', { name: 'Run graph' })
    expect(within(graph).getByRole('button', { name: 'List' })).toHaveAttribute('aria-pressed', 'true')
    expect(await within(graph).findByRole('list', { name: 'Run graph, in order' })).toBeInTheDocument()
  })

  it('FR450_states: loading, then an error with retry; an empty graph says so', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    server.use(
      http.get(graphRoute, async () => {
        await delay(50)
        return problem(500, 'UPSTREAM_ERROR', 'Boom')
      }),
    )
    const { user } = await openRuns(project.id)
    const graph = await screen.findByRole('region', { name: 'Run graph' })
    expect(within(graph).getByText('Loading the graph…')).toBeInTheDocument()
    expect(await within(graph).findByText("The graph couldn't load")).toBeInTheDocument()

    server.use(http.get(graphRoute, () => HttpResponse.json<Schemas['DefinitionGraphDto']>({ nodes: [], edges: [], groups: [] })))
    await user.click(within(graph).getByRole('button', { name: /Retry|Try again/ }))
    expect(await within(graph).findByText('Nothing to draw')).toBeInTheDocument()
  })

  it('FR450_pinned_hash: the graph is fetched for the run\'s pinned definition hash', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    const seen: string[] = []
    server.use(
      http.get(graphRoute, ({ params }) => {
        seen.push(`${String(params.pipelineId)}@${String(params.hash)}`)
        return undefined
      }),
    )
    pinDefinitionGraph(fixtureReviewDefinition.pipelineId, fixtureReviewDefinition.hash, {
      nodes: [{ id: 'draft', kind: 'agent', title: 'Pinned draft', stageId: 'draft', isStart: true }],
      edges: [],
      groups: [],
    })
    const { user } = await openRuns(project.id)
    const graph = await screen.findByRole('region', { name: 'Run graph' })
    await user.click(within(graph).getByRole('button', { name: 'List' }))
    expect(await within(graph).findByRole('button', { name: /^Pinned draft,/ })).toBeInTheDocument()
    expect(seen).toEqual([`${fixtureReviewDefinition.pipelineId}@${fixtureReviewDefinition.hash}`])
  })

  it.each(THEMES)('FR450_a11y: the run graph has no axe violations in either view (%s theme)', async (theme) => {
    setTheme(theme)
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    const { container, user } = await openRuns(project.id)
    const canvas = await screen.findByTestId('run-graph-canvas')
    await waitFor(() => {
      expect(within(canvas).getByText('Summarise')).toBeInTheDocument()
    })
    await within(region('Timeline')).findByText('Entered Draft')
    expect(await axeViolations(region('Run graph'))).toEqual([])
    await openList(user)
    expect(await axeViolations(container)).toEqual([])
  })
})
