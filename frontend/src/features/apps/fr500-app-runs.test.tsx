import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { beforeAll, describe, expect, it } from 'vitest'

import { liveJoins } from '../../engine/engine-routes.test-utils'
import { messageFor } from '../../lib/errors'
import { seedAppEngineRun, seedAppRun, seedAppWorkspace } from '../../mocks/handlers/app-runs'
import { appsDb, seedApp } from '../../mocks/handlers/apps'
import { seedUser, signInAs } from '../../mocks/handlers/auth'
import { pipelinesDb } from '../../mocks/handlers/pipeline-store'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { currentHref, renderRoute } from '../../test/render'
import { HIDDEN_PACK_CONTENT } from './app-run-agent-content'
import { APP_RUNS_EMPTY_COPY } from './app-runs-page'
import { APP_RUNS_PAGE_SIZE, nextDayStart } from './app-runs-api'

/** Signs in as the app's owner and seeds "Acme bot". */
function ownerWithApp() {
  signInAs({ systemRole: 'user' })
  return seedApp({ name: 'Acme bot' })
}

/** Below md (jsdom) a DataTable is a card list named by its caption, one item per row. */
const runsTable = () => screen.findByRole('list', { name: 'Runs' })
const bodyRows = (list: HTMLElement) => Array.from(list.querySelectorAll(':scope > li'))

describe('FR-500: an app’s runs and workspaces', () => {
  // renderRoute's first call loads every src/app route file (about 10 s cold). Pay it once here, under its own timeout,
  // so no test carries it against the 20 s test limit under CI parallelism.
  beforeAll(async () => {
    const { unmount } = await renderRoute('/login')
    unmount()
  }, 60_000)

  it('FR500_list_paging: newest first with pack, pipeline, subject, status and start, linked to the run; Load more follows the cursor', async () => {
    const app = ownerWithApp()
    const ws = seedAppWorkspace(app.id, { subject: 'u-17' })
    seedAppRun(ws, { pipeline: 'impulse-coach-0' })
    seedAppRun(ws, { pipeline: 'impulse-coach-1' })
    const newest = seedAppRun(ws, { pipeline: 'impulse-coach-2' })
    // Two runs a page, whatever limit the page asks for.
    appsDb.runPageSize = 2
    await renderRoute(`/apps/${app.id}/runs`)
    const user = userEvent.setup()

    const region = await screen.findByRole('region', { name: 'Runs' })
    const list = await within(region).findByRole('list', { name: 'Runs' })
    expect(bodyRows(list)).toHaveLength(2)
    const firstRow = within(bodyRows(list)[0] as HTMLElement)
    expect(firstRow.getByRole('link', { name: /^impulse-coach-2/ })).toHaveAttribute('href', `/apps/${app.id}/runs/${newest.id}`)
    expect(firstRow.getByText('coach 1.0.0')).toBeInTheDocument()
    expect(firstRow.getByText('u-17')).toBeInTheDocument()
    // FR-565 (§4.127): a completed run reads "Done".
    expect(firstRow.getByText('Done')).toBeInTheDocument()
    expect(firstRow.getByRole('time')).toBeInTheDocument()

    await user.click(within(region).getByRole('button', { name: 'Load more' }))
    await waitFor(() => {
      expect(bodyRows(list)).toHaveLength(3)
    })
    expect(within(region).queryByRole('button', { name: 'Load more' })).not.toBeInTheDocument()
    expect(appsDb.runQueries.map((q) => q.limit)).toEqual([String(APP_RUNS_PAGE_SIZE), String(APP_RUNS_PAGE_SIZE)])
  })

  it('FR500_subject_filter: a subject shows only its runs, a workspace links to its runs, and a bad subject is refused before sending', async () => {
    const app = ownerWithApp()
    const u17 = seedAppWorkspace(app.id, { subject: 'u-17' })
    const u18 = seedAppWorkspace(app.id, { subject: 'u-18' })
    seedAppRun(u17)
    seedAppRun(u17, { status: 'failed' })
    seedAppRun(u18)
    const { router } = await renderRoute(`/apps/${app.id}/runs`)
    const user = userEvent.setup()
    const table = await runsTable()
    expect(bodyRows(table)).toHaveLength(3)

    const filters = screen.getByRole('search', { name: 'Filter runs' })
    await user.type(within(filters).getByLabelText('Subject'), 'u 17')
    await user.click(within(filters).getByRole('button', { name: 'Apply filters' }))
    expect(within(filters).getByLabelText('Subject')).toHaveAccessibleDescription(/1 to 128 letters/)

    await user.clear(within(filters).getByLabelText('Subject'))
    await user.type(within(filters).getByLabelText('Subject'), 'u-17')
    await user.click(within(filters).getByRole('button', { name: 'Apply filters' }))
    await waitFor(() => {
      expect(currentHref(router)).toContain('subject=u-17')
    })
    await waitFor(async () => {
      expect(bodyRows(await runsTable())).toHaveLength(2)
    })
    expect(within(await runsTable()).queryByText('u-18')).not.toBeInTheDocument()

    // Status narrows further; Clear filters shows all again.
    await user.selectOptions(screen.getByLabelText('Status'), 'failed')
    await user.click(screen.getByRole('button', { name: 'Apply filters' }))
    await waitFor(async () => {
      expect(bodyRows(await runsTable())).toHaveLength(1)
    })
    await user.click(within(screen.getByRole('search', { name: 'Filter runs' })).getByRole('button', { name: 'Clear filters' }))
    await waitFor(async () => {
      expect(bodyRows(await runsTable())).toHaveLength(3)
    })

    // A workspace's "View runs" filters to its workflow and subject.
    const workspaces = screen.getByRole('list', { name: 'Workspaces' })
    await user.click(within(workspaces).getByRole('link', { name: 'View runs for u-18 in coach' }))
    await waitFor(async () => {
      expect(bodyRows(await runsTable())).toHaveLength(1)
    })
    expect(currentHref(router)).toContain('subject=u-18')
  })

  it('FR500_version_date_filter: version and start dates go into the URL and the query (whole UTC days, `to` exclusive), and a reversed range is refused', async () => {
    const app = ownerWithApp()
    const ws = seedAppWorkspace(app.id, { subject: 'u-17' })
    seedAppRun(ws, { version: '1.0.0', startedAt: '2026-12-01T10:00:00Z' })
    seedAppRun(ws, { version: '1.1.0', startedAt: '2026-12-03T10:00:00Z' })
    seedAppRun(ws, { version: '1.1.0', startedAt: '2026-12-08T10:00:00Z' })
    const { router } = await renderRoute(`/apps/${app.id}/runs`)
    const user = userEvent.setup()
    expect(bodyRows(await runsTable())).toHaveLength(3)
    const filters = screen.getByRole('search', { name: 'Filter runs' })

    fireEvent.change(within(filters).getByLabelText('Started from'), { target: { value: '2026-12-05' } })
    fireEvent.change(within(filters).getByLabelText('Started to'), { target: { value: '2026-12-02' } })
    await user.click(within(filters).getByRole('button', { name: 'Apply filters' }))
    expect(within(filters).getByLabelText('Started to')).toHaveAccessibleDescription('The end date must be on or after the start date.')

    await user.type(within(filters).getByLabelText('Version'), '1.1.0')
    fireEvent.change(within(filters).getByLabelText('Started from'), { target: { value: '2026-12-02' } })
    fireEvent.change(within(filters).getByLabelText('Started to'), { target: { value: '2026-12-03' } })
    await user.click(within(filters).getByRole('button', { name: 'Apply filters' }))
    await waitFor(async () => {
      expect(bodyRows(await runsTable())).toHaveLength(1)
    })
    const href = currentHref(router)
    expect(href).toContain('version=1.1.0')
    expect(href).toContain('from=2026-12-02')
    expect(href).toContain('to=2026-12-03')
    expect(appsDb.runQueries.at(-1)).toMatchObject({ version: '1.1.0', from: '2026-12-02T00:00:00Z', to: '2026-12-04T00:00:00Z' })
    // The form shows the applied filters (it remounts from the URL).
    expect(screen.getByLabelText('Version')).toHaveValue('1.1.0')
  })

  it('FR500_cancel: an active run has Cancel run; it asks first, cancels, refreshes and moves focus to the result', async () => {
    const app = ownerWithApp()
    const { app: run, engine } = seedAppEngineRun(seedAppWorkspace(app.id, { subject: 'u-17' }))
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    const user = userEvent.setup()
    const runSection = await screen.findByRole('region', { name: 'Run' })
    await user.click(await within(runSection).findByRole('button', { name: 'Cancel run' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Cancel this run?' })
    await user.click(within(dialog).getByRole('button', { name: 'Cancel run' }))

    const result = await screen.findByText(/^Run cancelled\./)
    await waitFor(() => {
      expect(result.closest('[tabindex="-1"]')).toHaveFocus()
    })
    expect(pipelinesDb.runs.find((r) => r.run.id === engine.run.id)?.run.status).toBe('cancelled')
    await waitFor(() => {
      expect(within(runSection).queryByRole('button', { name: 'Cancel run' })).not.toBeInTheDocument()
    })
    expect(within(runSection).getAllByText('Cancelled').length).toBeGreaterThan(0)
  })

  it('FR500_cancel_not_active: a run that ended meanwhile says so (RUN_NOT_ACTIVE)', async () => {
    const app = ownerWithApp()
    const { app: run } = seedAppEngineRun(seedAppWorkspace(app.id))
    server.use(http.post('*/api/pipeline-runs/:runId/cancel', () => problem(409, 'RUN_NOT_ACTIVE', 'The run is not active.')))
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Cancel run' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Cancel run' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(messageFor('RUN_NOT_ACTIVE', 'cancelAppRun'))
  })

  it('FR500_ended_run_no_cancel: a completed run has no Cancel run', async () => {
    const app = ownerWithApp()
    const { app: run, engine } = seedAppEngineRun(seedAppWorkspace(app.id))
    engine.run = { ...engine.run, status: 'completed', completedAt: '2026-12-08T10:00:00Z' }
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    expect(await screen.findByTestId('run-summary')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Cancel run' })).not.toBeInTheDocument()
  })

  it('FR500_gate_decided_by_app: a gate the app decided through the consumer API shows its actor app:<clientId> and its decidedBy label', async () => {
    const app = ownerWithApp()
    const { app: run, engine } = seedAppEngineRun(seedAppWorkspace(app.id, { subject: 'u-17' }))
    const gate = engine.gates[0]
    expect(gate).toBeDefined()
    if (gate) {
      Object.assign(gate, {
        status: 'approved',
        decidedAt: '2026-12-08T11:00:00Z',
        comment: 'Looks right',
        decidedByActor: `app:${app.clientId}`,
        decidedByLabel: 'sam@acme.test',
      })
    }
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    const decisions = await screen.findByRole('region', { name: 'Gate decisions' })
    const entry = within(decisions).getByTestId('app-run-gate-decision')
    expect(within(entry).getByText(`app:${app.clientId}`)).toBeInTheDocument()
    expect(within(entry).getByText('sam@acme.test')).toBeInTheDocument()
    expect(within(entry).getByText('Approved')).toBeInTheDocument()
    expect(within(entry).getByText('Looks right')).toBeInTheDocument()
    expect(await axeViolations(decisions)).toEqual([])
  })

  it('FR500_to_exclusive: the end date is sent as the next day’s start, across month and year ends', () => {
    expect(nextDayStart('2026-12-03')).toBe('2026-12-04T00:00:00Z')
    expect(nextDayStart('2026-12-31')).toBe('2027-01-01T00:00:00Z')
    expect(nextDayStart('2028-02-28')).toBe('2028-02-29T00:00:00Z')
  })

  it('FR500_cancelled_gate: a gate cancelled with its run isn’t listed as a decision', async () => {
    const app = ownerWithApp()
    const { app: run, engine } = seedAppEngineRun(seedAppWorkspace(app.id))
    engine.run = { ...engine.run, status: 'cancelled' }
    for (const gate of engine.gates) {
      gate.status = 'cancelled'
    }
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    expect(await screen.findByTestId('run-summary')).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Gate decisions' })).not.toBeInTheDocument()
  })

  it('FR500_owner_unknown: when the user’s apps can’t load, the page offers a retry rather than the not-owner notice', async () => {
    const app = ownerWithApp()
    server.use(http.get('*/api/apps', () => new HttpResponse(null, { status: 500 })))
    await renderRoute(`/apps/${app.id}/runs`)
    expect(await screen.findByText("The app couldn't load")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /try again|retry/i })).toBeInTheDocument()
    expect(screen.queryByText("Only the app's owner sees its runs")).not.toBeInTheDocument()
  })

  it('FR500_empty: an app with no runs explains that runs start through the consumer API and links to its credentials', async () => {
    const app = ownerWithApp()
    const { container } = await renderRoute(`/apps/${app.id}/runs`)
    const runs = await screen.findByRole('region', { name: 'Runs' })
    expect(await within(runs).findByText('No runs yet')).toBeInTheDocument()
    expect(within(runs).getByText(APP_RUNS_EMPTY_COPY)).toBeInTheDocument()
    expect(within(runs).getByRole('link', { name: 'Credentials and endpoints' })).toHaveAttribute('href', `/apps/${app.id}`)
    expect(await screen.findByText('No workspaces')).toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR500_delete_workspace: Delete asks first, says it deletes the runs and artifacts, then focuses the Workspaces heading', async () => {
    const app = ownerWithApp()
    const u17 = seedAppWorkspace(app.id, { subject: 'u-17' })
    seedAppRun(u17)
    seedAppRun(u17)
    seedAppWorkspace(app.id, { subject: 'u-18' })
    await renderRoute(`/apps/${app.id}/runs`)
    const user = userEvent.setup()
    const workspaces = await screen.findByRole('list', { name: 'Workspaces' })
    expect(within(workspaces).getByText('2')).toBeInTheDocument()

    await user.click(within(workspaces).getByRole('button', { name: 'Delete workspace u-17 in coach' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Delete this workspace?' })
    expect(dialog).toHaveTextContent('deletes the coach workspace for u-17 with its 2 runs and their artifacts')
    await user.click(within(dialog).getByRole('button', { name: 'Delete workspace' }))

    await waitFor(() => {
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    })
    expect(appsDb.deletedWorkspaces).toEqual([u17.id])
    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 2, name: 'Workspaces' })).toHaveFocus()
    })
    await waitFor(() => {
      expect(within(screen.getByRole('list', { name: 'Workspaces' })).queryByText('u-17')).not.toBeInTheDocument()
    })
    expect(await screen.findByText('No runs yet')).toBeInTheDocument()
  })

  it('FR500_delete_workspace_404: a workspace already deleted says so and the list refreshes', async () => {
    const app = ownerWithApp()
    seedAppWorkspace(app.id, { subject: 'u-17' })
    // Deleted elsewhere (e.g. in another tab) after the list loaded.
    server.use(
      http.delete('*/api/apps/:appId/workspaces/:workspaceId', () => {
        appsDb.workspaces = []
        return problem(404, 'NOT_FOUND', 'The workspace was not found.')
      }),
    )
    await renderRoute(`/apps/${app.id}/runs`)
    const user = userEvent.setup()
    const workspaces = await screen.findByRole('list', { name: 'Workspaces' })
    await user.click(within(workspaces).getByRole('button', { name: 'Delete workspace u-17 in coach' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete workspace' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(messageFor('NOT_FOUND', 'deleteAppWorkspace'))
    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 2, name: 'Workspaces' })).toHaveFocus()
    })
    expect(await screen.findByText('No workspaces')).toBeInTheDocument()
  })

  it('FR500_hidden_content: a run of a pack the owner didn’t publish shows the engine views, "Hidden" for input and output, and error codes as given', async () => {
    const app = ownerWithApp()
    const ws = seedAppWorkspace(app.id, { subject: 'u-17', hidden: true })
    const { app: run } = seedAppEngineRun(ws)
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    const user = userEvent.setup()

    expect(await screen.findByRole('heading', { level: 1, name: 'Acme bot run' })).toBeInTheDocument()
    expect(await screen.findByTestId('run-summary')).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Stages' })).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Timeline' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Prompt versions' })).not.toBeInTheDocument()

    const agents = screen.getByRole('region', { name: 'Agent input and output' })
    await within(agents).findAllByText('Hidden')
    expect(within(agents).getAllByText(HIDDEN_PACK_CONTENT, { exact: false }).length).toBeGreaterThan(0)
    const failed = within(agents).getByText('AGENT_FAILED')
    // The details open: both Input and Output say Hidden, never "none recorded".
    for (const summary of within(agents).getAllByText('programme-planner')) {
      await user.click(summary)
    }
    expect(within(agents).getAllByTestId('pack-content-hidden').length).toBeGreaterThanOrEqual(2)
    expect(within(agents).queryByText(/Do the plan work/)).not.toBeInTheDocument()
    expect(failed).toBeInTheDocument()
    expect(screen.queryByText(/weekly load rises/)).not.toBeInTheDocument()
    expect(await axeViolations(agents)).toEqual([])
  })

  it('FR500_visible_content: the owner’s own pack shows each agent run’s input and output', async () => {
    const app = ownerWithApp()
    const ws = seedAppWorkspace(app.id, { subject: 'u-17' })
    const { app: run } = seedAppEngineRun(ws)
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    const agents = await screen.findByRole('region', { name: 'Agent input and output' })
    expect(await within(agents).findAllByText(/Do the plan work/)).not.toHaveLength(0)
    expect(within(agents).queryByTestId('pack-content-hidden')).not.toBeInTheDocument()
  })

  it('FR500_run_not_in_app: a run outside the app’s workspaces is "Run not found"', async () => {
    const app = ownerWithApp()
    const other = seedApp({ name: 'Other bot' })
    const { app: run } = seedAppEngineRun(seedAppWorkspace(other.id))
    seedAppWorkspace(app.id)
    await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    expect(await screen.findByRole('heading', { name: 'Run not found' })).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: 'Back to the runs' })).toHaveLength(2)
  })

  it('FR500_admin_not_owner: an admin reading another user’s app sees no Runs section, and its runs page calls no owner-only route', async () => {
    let ownerOnlyCalls = 0
    const count = () => {
      ownerOnlyCalls += 1
      return problem(404, 'NOT_FOUND', 'The app was not found.')
    }
    server.use(http.get('*/api/apps/:appId/runs', count), http.get('*/api/apps/:appId/workspaces', count))
    const other = seedUser({ name: 'Grace' })
    signInAs({ systemRole: 'admin', name: 'Ada' })
    const app = seedApp({ name: 'Grace bot', ownerId: other.id })

    const first = await renderRoute(`/apps/${app.id}`)
    expect(await screen.findByRole('region', { name: 'Credentials and endpoints' })).toBeInTheDocument()
    await waitFor(() => {
      expect(screen.queryByText(/^Loading\b/)).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('link', { name: 'Runs and workspaces' })).not.toBeInTheDocument()
    first.unmount()

    await renderRoute(`/apps/${app.id}/runs`)
    expect(await screen.findByText('Only the app\'s owner sees its runs')).toBeInTheDocument()
    expect(screen.queryByRole('list', { name: 'Runs' })).not.toBeInTheDocument()
    expect(ownerOnlyCalls).toBe(0)
  })

  it('FR500_overview_link: the owner’s app page links to its runs and workspaces', async () => {
    const app = ownerWithApp()
    await renderRoute(`/apps/${app.id}`)
    const section = await screen.findByRole('region', { name: 'Runs' })
    expect(within(section).getByRole('link', { name: 'Runs and workspaces' })).toHaveAttribute('href', `/apps/${app.id}/runs`)
  })
  it('FR499_live_run_detail: a gateUpdated and a pipelineRunUpdated message refetch the run page, which shows the decision and the ended run without a reload', async () => {
    const app = ownerWithApp()
    const { app: run, engine } = seedAppEngineRun(seedAppWorkspace(app.id, { subject: 'u-17' }))
    const { live } = await renderRoute(`/apps/${app.id}/runs/${run.id}`)
    const runSection = await screen.findByRole('region', { name: 'Run' })
    expect(await within(runSection).findByRole('button', { name: 'Cancel run' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Gate decisions' })).not.toBeInTheDocument()
    await waitFor(() => {
      expect(liveJoins(live, engine.run.projectId)).toBe(1)
    })

    // The consumer API decided the gate and the run ended (relayed to api by NOTIFY tevrin_live): the server's state
    // changes first, then the hub messages arrive.
    const gate = engine.gates[0]
    if (!gate) {
      throw new Error('no gate')
    }
    Object.assign(gate, { status: 'approved', decidedAt: '2026-12-08T11:00:00Z', decidedByActor: `app:${app.clientId}` })
    engine.run = { ...engine.run, status: 'completed', completedAt: '2026-12-08T11:00:01Z' }
    live.latest.emitPipeline({ type: 'gateUpdated', gate })
    live.latest.emitPipeline({ type: 'pipelineRunUpdated', run: engine.run })

    const decisions = await screen.findByRole('region', { name: 'Gate decisions' })
    expect(within(decisions).getByText(`app:${app.clientId}`)).toBeInTheDocument()
    await waitFor(() => {
      expect(within(runSection).queryByRole('button', { name: 'Cancel run' })).not.toBeInTheDocument()
    })
  })
})
