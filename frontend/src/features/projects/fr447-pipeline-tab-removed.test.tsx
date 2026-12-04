import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { appPaths } from '../../lib/app-paths'
import { signInAs } from '../../mocks/handlers/auth'
import { seedEngineProject, seedProject } from '../../mocks/handlers/projects'
import { pageFiles } from '../../test/app-routes'
import { renderRoute } from '../../test/render'
import { MOVED_RUNS_DISMISSED_KEY } from './moved-runs-notice'

describe('FR-447: the SDLC Pipeline tab is gone', () => {
  it.each(['pipeline', 'pipeline/replay'])('FR447_not_found: /projects/{id}/%s renders the not-found page', async (rest) => {
    signInAs({ systemRole: 'user' })
    const project = seedProject({ name: 'Inventory tracker' })
    await renderRoute(`/projects/${project.id}/${rest}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
  })

  it('FR447_route_parity: no app path or page serves /projects/{id}/pipeline', () => {
    // Engine projects have a Pipelines builder page (FR-459); only SDLC project paths are checked here.
    expect(appPaths.filter((p) => p.startsWith('/projects/') && p.includes('/pipeline'))).toEqual([])
    expect(pageFiles.filter((f) => f.includes('[projectId]') && f.includes('/pipeline/'))).toEqual([])
  })

  it('FR447_no_nav_item: the project sidebar has no Pipeline item', async () => {
    signInAs({ systemRole: 'user' })
    const project = seedProject({ name: 'Inventory tracker' })
    await renderRoute(`/projects/${project.id}/activity`)
    const [nav] = await screen.findAllByRole('navigation', { name: 'Project sections' })
    if (!nav) {
      throw new Error('No project navigation')
    }
    await within(nav).findByText('Activity')
    expect(within(nav).queryByText('Pipeline')).not.toBeInTheDocument()
  })
})

describe('FR-447: moved runs notice', () => {
  it('FR447_moved_notice: an SDLC project whose runs moved links to the new engine projects, and the notice can be dismissed', async () => {
    signInAs({ systemRole: 'user' })
    const coach = seedEngineProject({ name: 'Impulse · Impulse coaching', packId: 'coach' })
    const careers = seedEngineProject({ name: 'Impulse · Job applications', packId: 'careers' })
    // Named like a moved project, but not in `movedTo`: not listed.
    seedEngineProject({ name: 'Impulse · Forecasting desk', packId: 'forecasting' })
    const project = seedProject({
      name: 'Impulse',
      movedTo: [
        { id: coach.id, name: coach.name, packId: 'coach' },
        { id: careers.id, name: careers.name, packId: 'careers' },
      ],
    })
    await renderRoute(`/projects/${project.id}`)
    const user = userEvent.setup()

    const notice = await screen.findByTestId('moved-runs-notice')
    expect(within(notice).getByRole('heading', { name: "This project's other pipeline runs have moved" })).toBeInTheDocument()
    expect(within(notice).getAllByRole('link').map((a) => [a.textContent, a.getAttribute('href')])).toEqual([
      [coach.name, `/engine/${coach.id}`],
      [careers.name, `/engine/${careers.id}`],
    ])

    await user.click(within(notice).getByRole('button', { name: 'Dismiss the notice about moved runs' }))
    expect(screen.queryByTestId('moved-runs-notice')).not.toBeInTheDocument()
    expect(localStorage.getItem(`${MOVED_RUNS_DISMISSED_KEY}.${project.id}`)).toBe('1')
  })

  it('FR447_notice_stays_dismissed: a dismissed notice stays hidden on the next visit', async () => {
    signInAs({ systemRole: 'user' })
    const coach = seedEngineProject({ name: 'Impulse · Impulse coaching', packId: 'coach' })
    const project = seedProject({ name: 'Impulse', movedTo: [{ id: coach.id, name: coach.name, packId: 'coach' }] })
    localStorage.setItem(`${MOVED_RUNS_DISMISSED_KEY}.${project.id}`, '1')
    await renderRoute(`/projects/${project.id}`)
    await screen.findByRole('region', { name: 'Key figures' })
    expect(screen.queryByTestId('moved-runs-notice')).not.toBeInTheDocument()
  })

  it('FR447_no_notice: a project with nothing moved shows no notice', async () => {
    signInAs({ systemRole: 'user' })
    const project = seedProject({ name: 'Inventory tracker' })
    seedEngineProject({ name: 'Morning runs', packId: 'coach' })
    await renderRoute(`/projects/${project.id}`)
    await screen.findByRole('region', { name: 'Key figures' })
    expect(screen.queryByTestId('moved-runs-notice')).not.toBeInTheDocument()
  })
})
