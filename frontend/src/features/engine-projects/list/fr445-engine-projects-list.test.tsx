import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../../mocks/handlers/auth'
import { seedFixtureRun } from '../../../mocks/handlers/pipeline-seeds'
import { problem } from '../../../mocks/handlers/problem'
import { seedEngineProject, seedProject } from '../../../mocks/handlers/projects'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { currentHref, renderRoute } from '../../../test/render'
import { ENGINE_EMPTY_COPY } from './engine-projects-list-page'

/** One SDLC project and one engine project (bound to coach), both the user's. */
function seedBoth() {
  signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
  const sdlc = seedProject({ name: 'Inventory tracker' })
  const engine = seedEngineProject({ name: 'Morning runs', packId: 'coach' })
  return { sdlc, engine }
}

/** Below md (jsdom) the DataTable is a card list named by its caption. */
const table = () => screen.findByRole('list', { name: 'Engine projects' })

describe('FR-445: engine project lists', () => {
  it('FR445_lists_by_kind / FR528_routes: /build lists only the SDLC (build) project', async () => {
    seedBoth()
    await renderRoute('/build')
    const projects = await screen.findByRole('list', { name: 'Build projects' })
    expect(within(projects).getByText('Inventory tracker')).toBeInTheDocument()
    expect(within(projects).queryByText('Morning runs')).not.toBeInTheDocument()
  })

  it('FR445_lists_by_kind: /engine lists only the engine project, with its pack', async () => {
    const { engine } = seedBoth()
    await renderRoute('/engine')
    expect(await screen.findByRole('heading', { level: 1, name: 'Engine projects' })).toBeInTheDocument()
    const list = await table()
    expect(within(list).getByText('Morning runs').closest('a')).toHaveAttribute('href', `/engine/${engine.id}`)
    expect(within(list).queryByText('Inventory tracker')).not.toBeInTheDocument()
    expect(within(list).getByText('Impulse coaching')).toBeInTheDocument()
    expect(within(list).getByText('Official pack')).toBeInTheDocument()
    expect(document.title).toBe('Engine projects · Tevrin')
  })

  it('FR445_empty: the empty state offers New engine project', async () => {
    signInAs({ systemRole: 'user' })
    seedProject({ name: 'Inventory tracker' })
    await renderRoute('/engine')
    expect(await screen.findByText('No engine projects yet')).toBeInTheDocument()
    expect(screen.getByText(`${ENGINE_EMPTY_COPY}.`)).toBeInTheDocument()
    const links = screen.getAllByRole('link', { name: /New engine project/ })
    expect(links.every((l) => l.getAttribute('href') === '/engine/new')).toBe(true)
  })

  it('FR445_error: a load error shows the shared error state with a retry', async () => {
    signInAs({ systemRole: 'user' })
    server.use(http.get('*/api/projects', () => problem(500, 'UPSTREAM_ERROR', 'Boom')))
    await renderRoute('/engine')
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Your engine projects couldn't load")
    expect(within(alert).getByRole('button', { name: 'Try again' })).toBeInTheDocument()
  })

  it('FR445_pending_gates: each row counts its pending gates, linking to the gate inbox', async () => {
    const { engine } = seedBoth()
    const quiet = seedEngineProject({ name: 'Evening runs', packId: 'coach' })
    seedFixtureRun(engine)
    await renderRoute('/engine')
    const list = await table()
    const row = (name: string) => within(list).getByText(name).closest('li') as HTMLElement
    const gatesLink = () => [...row('Morning runs').querySelectorAll('a')].find((a) => a.getAttribute('href') === '/gates')
    await waitFor(() => {
      expect(gatesLink()).toHaveTextContent('1 pending gate')
    })
    expect(within(row(quiet.name)).getByText('None')).toBeInTheDocument()
  })

  it('FR445_filters: search, the pack-source filter and sort live in the URL', async () => {
    seedBoth()
    seedEngineProject({ name: 'Applications', packId: 'careers' })
    await renderRoute('/engine')
    const user = userEvent.setup()
    await table()

    await user.selectOptions(screen.getByLabelText('Sort by'), 'name')
    await user.selectOptions(screen.getByLabelText('Order'), 'asc')
    await waitFor(() => {
      expect(currentHref()).toBe('/engine?sortBy=name&sortOrder=asc')
    })
    await waitFor(async () => {
      const names = within(await table()).getAllByRole('link').map((l) => l.textContent)
      expect(names.filter((n) => n === 'Applications' || n === 'Morning runs')).toEqual(['Applications', 'Morning runs'])
    })

    await user.selectOptions(screen.getByLabelText('Pack source'), 'own')
    expect(await screen.findByText('No engine projects match your filters')).toBeInTheDocument()
    expect(currentHref()).toContain('source=own')
    await user.click(screen.getByRole('button', { name: 'Clear filters' }))
    await user.selectOptions(screen.getByLabelText('Pack source'), 'official')
    await waitFor(async () => {
      expect(within(await table()).getByRole('link', { name: 'Applications' })).toBeInTheDocument()
    })

    await user.type(screen.getByLabelText('Search by name'), 'morning{Enter}')
    await waitFor(async () => {
      expect(within(await table()).queryByRole('link', { name: 'Applications' })).not.toBeInTheDocument()
    })
    expect(currentHref()).toContain('search=morning')
  })

  it('FR445_a11y: /engine has no axe violations', async () => {
    seedBoth()
    const { container } = await renderRoute('/engine')
    await table()
    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-445: Home shows both kinds', () => {
  it('FR445_home_sections: SDLC and engine projects each under their own heading', async () => {
    const { sdlc, engine } = seedBoth()
    await renderRoute('/home')

    const recent = await screen.findByRole('region', { name: 'Recent build projects' })
    expect(await within(recent).findByRole('link', { name: sdlc.name })).toHaveAttribute('href', `/build/${sdlc.id}`)
    expect(within(recent).queryByText(engine.name)).not.toBeInTheDocument()

    const engines = await screen.findByRole('region', { name: 'Recent engine projects' })
    expect(await within(engines).findByRole('link', { name: engine.name })).toHaveAttribute('href', `/engine/${engine.id}`)
    expect(within(engines).getByText('Impulse coaching')).toBeInTheDocument()
    expect(within(engines).queryByText(sdlc.name)).not.toBeInTheDocument()
    expect(within(engines).getByRole('link', { name: 'View all engine projects' })).toHaveAttribute('href', '/engine')
    expect(within(engines).queryByText(/pending gate/)).not.toBeInTheDocument()
  })

  it('FR445_home_pending_gates: an engine project with a pending gate links to the gate inbox', async () => {
    const { engine } = seedBoth()
    seedFixtureRun(engine)
    await renderRoute('/home')
    const engines = await screen.findByRole('region', { name: 'Recent engine projects' })
    const link = await within(engines).findByRole('link', { name: /pending gate/ })
    expect(link).toHaveTextContent(`1 pending gate in ${engine.name}`)
    expect(link).toHaveAttribute('href', '/gates')
  })

  it('FR445_home_empty: without engine projects, Home offers New engine project', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/home')
    const engines = await screen.findByRole('region', { name: 'Recent engine projects' })
    expect(await within(engines).findByRole('link', { name: 'New engine project' })).toHaveAttribute('href', '/engine/new')
  })
})
