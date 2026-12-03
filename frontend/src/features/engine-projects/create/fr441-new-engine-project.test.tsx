import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../../api/client'
import { signInAs } from '../../../mocks/handlers/auth'
import { problem } from '../../../mocks/handlers/problem'
import { projectsDb } from '../../../mocks/handlers/projects'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { currentHref, renderRoute } from '../../../test/render'

async function openNew() {
  signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
  const utils = await renderRoute('/engine/new')
  await screen.findByRole('heading', { level: 1, name: 'New engine project' })
  return { ...utils, user: userEvent.setup() }
}

const packGroup = () => screen.findByRole('group', { name: 'Official pack' })

describe('FR-441: create an engine project', () => {
  it('FR441_official_packs_only: offers each official pack (GET /api/packs) by title with its pipelines; not blank or import', async () => {
    await openNew()
    const group = await packGroup()
    const radios = within(group).getAllByRole('radio')
    expect(radios.map((r) => r.getAttribute('value'))).toEqual(['studio', 'forecasting', 'coach', 'careers', 'markets'])
    expect(within(group).getByRole('radio', { name: 'Job applications' })).toHaveAttribute('value', 'careers')
    expect(within(group).getByText('Pipelines: Job application, Job applications digest')).toBeInTheDocument()
    expect(within(group).getByText('Pipeline: Impulse coaching')).toBeInTheDocument()
    expect(screen.queryByText(/blank/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/import/i)).not.toBeInTheDocument()
    expect(document.title).toBe('New engine project · Tevrin')
  })

  it('FR441_create: posts name, description and the official source, then opens the new project', async () => {
    const { user } = await openNew()
    await user.type(screen.getByLabelText('Name'), '  Morning runs ')
    await user.type(screen.getByLabelText('Description (optional)'), 'Training plans for the spring.')
    await user.click(within(await packGroup()).getByRole('radio', { name: 'Impulse coaching' }))
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))

    await waitFor(() => {
      expect(currentHref()).toMatch(/^\/engine\/[^/]+$/)
    })
    expect(requestsTo('POST', '/api/engine-projects').map((r) => r.body)).toEqual([
      { name: 'Morning runs', description: 'Training plans for the spring.', source: { type: 'official', packId: 'coach' } },
    ])
    const created = projectsDb.projects.find((p) => p.name === 'Morning runs')
    expect(created).toMatchObject({ kind: 'engine', pack: { slug: 'coach', kind: 'official' } })
    expect(currentHref()).toBe(`/engine/${created?.id ?? ''}`)
  })

  it('FR441_packs_empty: with no official packs the form says so', async () => {
    server.use(http.get('*/api/packs', () => HttpResponse.json<Schemas['PackSummaryDto'][]>([])))
    await openNew()
    expect(await screen.findByText('No packs are available')).toBeInTheDocument()
  })

  it('FR441_packs_error: a load error shows the error state with a retry, and Create stays disabled', async () => {
    server.use(http.get('*/api/packs', () => problem(500, 'UPSTREAM_ERROR', 'Boom')))
    await openNew()
    expect(await screen.findByText("The packs couldn't load")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Create engine project' })).toBeDisabled()
  })

  it('FR441_name_max: a name over 100 characters is refused before posting', async () => {
    const { user } = await openNew()
    const name = screen.getByLabelText('Name')
    expect(name).toHaveAttribute('maxLength', '100')
    await user.click(within(await packGroup()).getByRole('radio', { name: 'Impulse coaching' }))
    // maxLength stops typing past 100; a pasted value is still checked by the schema.
    name.removeAttribute('maxLength')
    await user.type(name, 'a'.repeat(101))
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    expect(await screen.findByRole('link', { name: 'Use at most 100 characters.' })).toHaveAttribute('href', '#engine-project-name')
    expect(requestsTo('POST', '/api/engine-projects')).toEqual([])
  })

  it('FR441_validation: a name and a pack are required; nothing is posted', async () => {
    const { user } = await openNew()
    await packGroup()
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    const alert = await screen.findByRole('alert')
    expect(within(alert).getByRole('link', { name: 'Enter a name for the engine project.' })).toHaveAttribute('href', '#engine-project-name')
    expect(within(alert).getByRole('link', { name: 'Choose a pack.' })).toBeInTheDocument()
    expect(requestsTo('POST', '/api/engine-projects')).toEqual([])
  })

  it('FR441_unknown_pack: a 404 for the pack shows on the pack field', async () => {
    const { user } = await openNew()
    server.use(http.post('*/api/engine-projects', () => problem(404, 'NOT_FOUND', 'The pack was not found.')))
    await user.type(screen.getByLabelText('Name'), 'Applications')
    await user.click(within(await packGroup()).getByRole('radio', { name: 'Job applications' }))
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    expect(await screen.findByText("That pack isn't available. Choose another.", { selector: 'a' })).toBeInTheDocument()
    expect(currentHref()).toBe('/engine/new')
  })

  it('FR441_a11y: the form has no axe violations', async () => {
    const { container } = await openNew()
    await packGroup()
    expect(await axeViolations(container)).toEqual([])
  })
})
