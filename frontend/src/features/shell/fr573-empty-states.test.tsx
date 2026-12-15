import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeAll, describe, expect, it } from 'vitest'

import { seedAppRun, seedAppWorkspace } from '../../mocks/handlers/app-runs'
import { seedApp } from '../../mocks/handlers/apps'
import { signInAs } from '../../mocks/handlers/auth'
import { renderRoute } from '../../test/render'
import { filtersFromSearch } from '../apps/app-runs-filters'
import { installRunControlMocks } from '../../engine/run-control/pipeline-harness.test-utils'
import { engineMemberOf, openEngine } from '../engine-projects/project/engine-project.test-utils'
import { statusesFor } from '../apps/app-runs-api'
import { INTEGRATION_GUIDE_URL } from '../apps/apps-list-page'

/** The empty state a heading belongs to. */
function emptyOf(heading: HTMLElement): HTMLElement {
  const empty = heading.closest<HTMLElement>('[data-testid="empty-state"]')
  if (!empty) throw new Error('no empty state')
  return empty
}

/** FR-556, FR-573: the empty state's pending mark: the mark with every segment pending, nothing current. */
function expectPendingMark(empty: HTMLElement) {
  const mark = empty.querySelector('[data-slot="segment-indicator"]')
  expect(mark).not.toBeNull()
  const segments = Array.from(mark?.querySelectorAll('[data-segment]') ?? [])
  expect(segments).toHaveLength(6)
  expect(segments.every((s) => s.getAttribute('data-state') === 'pending')).toBe(true)
}

describe('FR-573: empty states start from something real', () => {
  beforeAll(async () => {
    const { unmount } = await renderRoute('/login')
    unmount()
  }, 60_000)

  it('FR573_engine_projects: Start from an official pack opens /engine/new with the pack choice; Start blank', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/engine')
    const empty = emptyOf(await screen.findByRole('heading', { name: 'No engine projects yet' }))
    expectPendingMark(empty)
    expect(within(empty).getByRole('link', { name: 'Start from an official pack' })).toHaveAttribute('href', '/engine/new?source=official')
    expect(within(empty).getByRole('link', { name: 'Start blank' })).toHaveAttribute('href', '/engine/new')
  })

  it('FR573_engine_new_official: /engine/new?source=official opens with the official pack chosen', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/engine/new?source=official')
    expect(await screen.findByRole('radio', { name: /From an official pack/ })).toBeChecked()
    expect(await screen.findByRole('group', { name: 'Official pack' })).toBeInTheDocument()
  })

  it('FR573_engine_new_client_navigation: navigating to ?source=official on the open page switches the choice', async () => {
    signInAs({ systemRole: 'user' })
    const { router } = await renderRoute('/engine/new')
    expect(await screen.findByRole('radio', { name: /Start blank/ })).toBeChecked()
    await router.navigate({ href: '/engine/new?source=official' })
    await waitFor(() => {
      expect(screen.getByRole('radio', { name: /From an official pack/ })).toBeChecked()
    })
  })

  it('FR573_apps: Register an app and the integration guide', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/apps')
    const empty = emptyOf(await screen.findByRole('heading', { name: 'No apps yet' }))
    expectPendingMark(empty)
    expect(within(empty).getByRole('link', { name: 'Register an app' })).toHaveAttribute('href', '/apps/new')
    const guide = within(empty).getByRole('link', { name: /Read the integration guide/ })
    expect(guide).toHaveAttribute('href', INTEGRATION_GUIDE_URL)
    expect(INTEGRATION_GUIDE_URL).toBe('https://docs.tevrin.dev/guides/integrate-a-workflow/')
  })

  it('FR573_build_projects: Import a repository and New build project', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/build')
    const empty = emptyOf(await screen.findByRole('heading', { name: 'No build projects yet' }))
    expectPendingMark(empty)
    expect(within(empty).getByRole('link', { name: 'Import a repository' })).toHaveAttribute('href', '/build/new?source=import')
    expect(within(empty).getByRole('link', { name: 'New build project' })).toHaveAttribute('href', '/build/new')
  })

  it('FR573_runs: the engine runs empty state holds Start run for a Contributor', async () => {
    installRunControlMocks()
    const { project } = engineMemberOf('contributor')
    await openEngine(`/engine/${project.id}/runs`)
    const empty = emptyOf(await screen.findByRole('heading', { name: 'No runs yet' }))
    expectPendingMark(empty)
    // The button sits in the empty state (the heading's copy of it shows once there are runs).
    const start = await screen.findByRole('button', { name: 'Start run' })
    expect(start.closest('[data-testid="empty-state"]')).toHaveTextContent('No runs yet')
    expect(screen.getAllByRole('button', { name: 'Start run' })).toHaveLength(1)
  })

  it('FR573_gates: the empty gate inbox says "Nothing needs you right now" with the pending mark', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/gates')
    const empty = await screen.findByTestId('gate-inbox-empty')
    expect(empty).toHaveTextContent('Nothing needs you right now')
    expectPendingMark(empty)
  })
})

describe('D-1.0.0-100: one "Running" status option', () => {
  it('D100_filter_options: the app runs filter offers Running once, and ?status=active reads as Running', () => {
    expect(filtersFromSearch({ status: 'active' })).toEqual({ status: 'running' })
    expect(filtersFromSearch({ status: 'running' })).toEqual({ status: 'running' })
    expect(statusesFor('running')).toEqual(['running', 'active'])
    expect(statusesFor('failed')).toEqual(['failed'])
    expect(statusesFor(undefined)).toEqual(['any'])
  })

  it('D100_running_matches_both: filtering by Running lists active and running runs (the API is asked for each)', async () => {
    signInAs({ systemRole: 'user' })
    const app = seedApp({ name: 'Acme bot' })
    const workspace = seedAppWorkspace(app.id)
    seedAppRun(workspace, { status: 'active', pipeline: 'Active one' })
    seedAppRun(workspace, { status: 'running', pipeline: 'Running one' })
    seedAppRun(workspace, { status: 'failed', pipeline: 'Failed one' })
    await renderRoute(`/apps/${app.id}/runs`)
    const user = userEvent.setup()
    const filters = await screen.findByRole('search', { name: 'Filter runs' })
    const select = within(filters).getByLabelText('Status')
    const options = within(select).getAllByRole('option').map((o) => o.textContent)
    expect(options.filter((o) => o === 'Running')).toHaveLength(1)
    await user.selectOptions(select, 'Running')
    await user.click(within(filters).getByRole('button', { name: 'Apply filters' }))
    const list = await screen.findByRole('list', { name: 'Runs' })
    expect(await within(list).findByText('Active one')).toBeInTheDocument()
    expect(within(list).getByText('Running one')).toBeInTheDocument()
    expect(within(list).queryByText('Failed one')).not.toBeInTheDocument()
  })
})
