import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../../api/client'
import { signInAs } from '../../../mocks/handlers/auth'
import { problem } from '../../../mocks/handlers/problem'
import { projectsDb } from '../../../mocks/handlers/projects'
import { userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { currentHref, renderRoute } from '../../../test/render'
import { packFile } from '../../pack-builder/pack-builder.test-utils'

async function openNew() {
  signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
  const utils = await renderRoute('/engine/new')
  await screen.findByRole('heading', { level: 1, name: 'New engine project' })
  return { ...utils, user: userEvent.setup() }
}

const packGroup = () => screen.findByRole('group', { name: 'Official pack' })

/** Picks how to start; the official packs appear only for `From an official pack`. */
async function startFrom(user: ReturnType<typeof userEvent.setup>, label: 'Start blank' | 'From an official pack' | 'From a pack file') {
  await user.click(within(screen.getByRole('group', { name: 'Start from' })).getByRole('radio', { name: label }))
}

describe('FR-441: create an engine project', () => {
  it('FR441_sources: starts blank by default, and offers an official pack or a pack file', async () => {
    const { user } = await openNew()
    const sources = within(screen.getByRole('group', { name: 'Start from' })).getAllByRole('radio')
    expect(sources.map((r) => r.getAttribute('value'))).toEqual(['blank', 'official', 'import'])
    expect(screen.getByRole('radio', { name: 'Start blank' })).toBeChecked()
    expect(screen.queryByRole('group', { name: 'Official pack' })).not.toBeInTheDocument()
    await startFrom(user, 'From a pack file')
    expect(screen.getByLabelText('Pack file')).toHaveAttribute('accept', '.zip')
  })

  it('FR441_official_packs: offers each official pack (GET /api/packs) by title with its pipelines', async () => {
    const { user } = await openNew()
    await startFrom(user, 'From an official pack')
    const group = await packGroup()
    const radios = within(group).getAllByRole('radio')
    expect(radios.map((r) => r.getAttribute('value'))).toEqual(['studio', 'forecasting', 'coach', 'careers', 'markets'])
    expect(within(group).getByRole('radio', { name: 'Job applications' })).toHaveAttribute('value', 'careers')
    expect(within(group).getByText('Pipelines: Job application, Job applications digest')).toBeInTheDocument()
    expect(within(group).getByText('Pipeline: Impulse coaching')).toBeInTheDocument()
    expect(document.title).toBe('New engine project · Tevrin')
  })

  it('FR441_create: posts name, description and the official source, then opens the new project', async () => {
    const { user } = await openNew()
    await user.type(screen.getByLabelText('Name'), '  Morning runs ')
    await user.type(screen.getByLabelText('Description (optional)'), 'Training plans for the spring.')
    await startFrom(user, 'From an official pack')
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

  it('FR441_blank: a blank project gets its own empty pack and opens on its Overview', async () => {
    const { user } = await openNew()
    await user.type(screen.getByLabelText('Name'), 'Triage desk')
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    await waitFor(() => {
      expect(currentHref()).toMatch(/^\/engine\/[^/]+$/)
    })
    expect(requestsTo('POST', '/api/engine-projects').map((r) => r.body)).toEqual([{ name: 'Triage desk', description: null, source: { type: 'blank' } }])
    const created = projectsDb.projects.find((p) => p.name === 'Triage desk')
    expect(created).toMatchObject({ kind: 'engine', pack: { kind: 'user', slug: null } })
    expect(await screen.findByRole('link', { name: 'Agents' })).toHaveAttribute('href', `/engine/${created?.id ?? ''}/agents`)
  })

  it('FR441_import: a pack file creates the project, then imports the file into its pack', async () => {
    userPacksDb.zips['triage.zip'] = { agents: [{ key: 'writer', title: 'Writer', description: '', prompt: 'Write.', promptVersion: 1, model: null, tools: [], usedBy: [], version: 1, llm: null, llmWarning: null }] }
    const { user } = await openNew()
    await user.type(screen.getByLabelText('Name'), 'Triage desk')
    await startFrom(user, 'From a pack file')
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    expect(await screen.findByRole('link', { name: 'Choose a pack file (.zip).' })).toHaveAttribute('href', '#engine-project-file')
    expect(requestsTo('POST', '/api/engine-projects')).toEqual([])

    await user.upload(screen.getByLabelText('Pack file'), packFile('triage.zip', 'PK'))
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    await waitFor(() => {
      expect(currentHref()).toMatch(/^\/engine\/[^/]+$/)
    })
    expect(requestsTo('POST', '/api/engine-projects').map((r) => r.body)).toEqual([{ name: 'Triage desk', description: null, source: { type: 'import' } }])
    expect(userPacksDb.packs[0]?.agents.map((a) => a.key)).toEqual(['writer'])
  })

  it('FR441_import_problems: if the file has problems the project exists, and the page lists them with a retry', async () => {
    const { user } = await openNew()
    await user.type(screen.getByLabelText('Name'), 'Triage desk')
    await startFrom(user, 'From a pack file')
    await user.upload(screen.getByLabelText('Pack file'), packFile('broken.zip', 'PK'))
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    expect(await screen.findByText('Triage desk was created, but its pack file couldn\'t be imported.')).toBeInTheDocument()
    expect(screen.getByRole('list', { name: 'Import problems' })).toHaveTextContent('broken.zip: The zip is empty.')
    const created = projectsDb.projects.find((p) => p.name === 'Triage desk')
    expect(screen.getByRole('link', { name: 'Open the project' })).toHaveAttribute('href', `/engine/${created?.id ?? ''}`)
    expect(screen.getByRole('button', { name: 'Import again' })).toBeInTheDocument()
  })

  it('FR441_packs_empty: with no official packs the form says so', async () => {
    server.use(http.get('*/api/packs', () => HttpResponse.json<Schemas['PackSummaryDto'][]>([])))
    const { user } = await openNew()
    await startFrom(user, 'From an official pack')
    expect(await screen.findByText('No packs are available')).toBeInTheDocument()
  })

  it('FR441_packs_error: a load error shows the error state with a retry, and Create stays disabled', async () => {
    server.use(http.get('*/api/packs', () => problem(500, 'UPSTREAM_ERROR', 'Boom')))
    const { user } = await openNew()
    await startFrom(user, 'From an official pack')
    expect(await screen.findByText("The packs couldn't load")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Create engine project' })).toBeDisabled()
  })

  it('FR441_name_max: a name over 100 characters is refused before posting', async () => {
    const { user } = await openNew()
    const name = screen.getByLabelText('Name')
    expect(name).toHaveAttribute('maxLength', '100')
    // maxLength stops typing past 100; a pasted value is still checked by the schema.
    name.removeAttribute('maxLength')
    await user.type(name, 'a'.repeat(101))
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    expect(await screen.findByRole('link', { name: 'Use at most 100 characters.' })).toHaveAttribute('href', '#engine-project-name')
    expect(requestsTo('POST', '/api/engine-projects')).toEqual([])
  })

  it('FR441_validation: a name is required, and a pack when starting from one; nothing is posted', async () => {
    const { user } = await openNew()
    await startFrom(user, 'From an official pack')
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
    await startFrom(user, 'From an official pack')
    await user.click(within(await packGroup()).getByRole('radio', { name: 'Job applications' }))
    await user.click(screen.getByRole('button', { name: 'Create engine project' }))
    expect(await screen.findByText("That pack isn't available. Choose another.", { selector: 'a' })).toBeInTheDocument()
    expect(currentHref()).toBe('/engine/new')
  })

  it('FR441_a11y: the form has no axe violations', async () => {
    const { container, user } = await openNew()
    await startFrom(user, 'From an official pack')
    await packGroup()
    expect(await axeViolations(container)).toEqual([])
  })
})
