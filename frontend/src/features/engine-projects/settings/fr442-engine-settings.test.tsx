import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import type { ProjectRole } from '../../../lib/permissions'
import { seedUser, signInAs } from '../../../mocks/handlers/auth'
import { projectsDb, seedEngineProject } from '../../../mocks/handlers/projects'
import { requestsTo } from '../../../test/project-settings'
import { currentHref, renderRoute } from '../../../test/render'

function seedEngine(role: ProjectRole = 'owner') {
  const owner = seedUser({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const members = [{ userId: me.id, role }, ...(role === 'owner' ? [] : [{ userId: owner.id, role: 'owner' as const }])]
  return seedEngineProject({ name: 'Morning runs', description: 'Training plans.', packId: 'coach', members })
}

async function openSettings(path: string) {
  const utils = await renderRoute(path)
  const nav = await screen.findByRole('navigation', { name: 'Settings sections' })
  return { ...utils, nav, user: userEvent.setup() }
}

const sectionLinks = (nav: HTMLElement) => within(nav).getAllByRole('link').map((a) => [a.textContent, a.getAttribute('href')])

describe('FR-442: engine project settings', () => {
  it('FR442_sections: an Owner sees General, Members, LLM, Notifications and Danger; no Git, Stack or Deployment', async () => {
    const project = seedEngine()
    const { nav } = await openSettings(`/engine/${project.id}/settings/general`)
    expect(sectionLinks(nav)).toEqual([
      ['General', `/engine/${project.id}/settings/general`],
      ['Members', `/engine/${project.id}/settings/members`],
      ['LLM', `/engine/${project.id}/settings/llm`],
      ['Notifications', `/engine/${project.id}/settings/notifications`],
      ['Danger zone', `/engine/${project.id}/settings/danger`],
    ])
    expect(within(nav).getByRole('link', { name: 'General' })).toHaveAttribute('aria-current', 'page')
    expect(await screen.findByLabelText('Name')).toHaveValue('Morning runs')
    expect(screen.getByLabelText('Description (optional)')).toHaveValue('Training plans.')
    expect(screen.getByText('Impulse coaching (official)')).toBeInTheDocument()
  })

  it.each(['git', 'stack', 'deployment', 'nope'])('FR442_not_found: /engine/{id}/settings/%s is the not-found page', async (section) => {
    const project = seedEngine()
    await renderRoute(`/engine/${project.id}/settings/${section}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Settings sections' })).not.toBeInTheDocument()
  })

  it('FR442_index: /engine/{id}/settings opens General', async () => {
    const project = seedEngine()
    await openSettings(`/engine/${project.id}/settings`)
    await waitFor(() => {
      expect(currentHref()).toBe(`/engine/${project.id}/settings/general`)
    })
  })

  it('FR442_general: an Owner renames and describes the project (an emptied description clears it)', async () => {
    const project = seedEngine()
    const { user } = await openSettings(`/engine/${project.id}/settings/general`)
    const name = await screen.findByLabelText('Name')
    await user.clear(name)
    await user.type(name, 'Spring runs')
    await user.clear(screen.getByLabelText('Description (optional)'))
    await user.click(screen.getByRole('button', { name: 'Save changes' }))
    expect(await screen.findByText('Settings saved.')).toBeInTheDocument()
    expect(requestsTo('PATCH', `/projects/${project.id}`).map((r) => r.body)).toEqual([{ name: 'Spring runs', description: '' }])
    expect(projectsDb.projects.find((p) => p.id === project.id)).toMatchObject({ name: 'Spring runs', description: null })
  })

  it('FR442_viewer: General read-only, Members and LLM; Owner-only sections go to General', async () => {
    const project = seedEngine('viewer')
    const { nav } = await openSettings(`/engine/${project.id}/settings/danger`)
    await waitFor(() => {
      expect(currentHref()).toBe(`/engine/${project.id}/settings/general`)
    })
    expect(sectionLinks(nav).map(([label]) => label)).toEqual(['General', 'Members', 'LLM'])
    expect(await screen.findByText('Only project Owners can change these settings.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save changes' })).not.toBeInTheDocument()
  })

  it('FR442_danger: deleting (with the typed name) removes the project and opens /engine', async () => {
    const project = seedEngine()
    const { user } = await openSettings(`/engine/${project.id}/settings/danger`)
    expect(screen.queryByText(/Roll back/i)).not.toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: 'Delete project' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Delete Morning runs?' })
    await user.type(within(dialog).getByLabelText('Type the project name (Morning runs) to confirm'), 'Morning runs')
    await user.click(within(dialog).getByRole('button', { name: 'Delete project permanently' }))
    await waitFor(() => {
      expect(currentHref()).toBe('/engine')
    })
    expect(projectsDb.projects.some((p) => p.id === project.id)).toBe(false)
  })
})
