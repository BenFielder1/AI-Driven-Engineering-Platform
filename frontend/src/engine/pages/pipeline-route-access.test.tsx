import { screen, within } from '@testing-library/react'
import { beforeEach, describe, expect, it } from 'vitest'

import { nextId, signInAs } from '../../mocks/handlers/auth'
import { seedReleaseVersions } from '../../mocks/handlers/versions'
import { renderRoute } from '../../test/render'
import { ROUTE_TESTS, runsPath, seedEngineProject, waitForRuns } from '../engine-routes.test-utils'
import { installRunControlMocks, memberOf } from '../run-control/pipeline-harness.test-utils'

beforeEach(() => {
  installRunControlMocks()
})

/** An engine project bound to the coach pack (its pipeline is engine-controlled, so Start run applies). */
const coach = () => ({ kind: 'engine' as const, pack: { id: nextId(), kind: 'official' as const, slug: 'coach', title: 'Coach' } })

/** The real /engine/:id/runs route (FR-446): the host maps the project access onto the engine's `access`. */
async function openRoute(path: string) {
  await renderRoute(path)
  await waitForRuns()
  // Feedback renders for every role once the registry loads, so the role-gated controls have settled by then.
  expect(await screen.findByRole('region', { name: 'Feedback' })).toBeInTheDocument()
  await screen.findByRole('combobox', { name: 'Agent' })
}

const startRun = () => screen.queryByRole('button', { name: 'Start run' })
const triggersItem = () => within(screen.getByRole('navigation', { name: 'Engine project sections' })).queryByRole('link', { name: 'Triggers' })

describe('FR-362, FR-366, FR-446: the Runs route passes the project role to the engine UI', ROUTE_TESTS, () => {
  it('FR362_route_viewer_sees_no_start_run_or_triggers', async () => {
    const { project } = memberOf('viewer', coach())
    await openRoute(runsPath(project.id))
    expect(startRun()).not.toBeInTheDocument()
    expect(triggersItem()).not.toBeInTheDocument()
  })

  it('FR362_route_contributor_sees_start_run_but_no_triggers', async () => {
    const { project } = memberOf('contributor', coach())
    await openRoute(runsPath(project.id))
    expect(await screen.findByRole('button', { name: 'Start run' })).toBeInTheDocument()
    expect(triggersItem()).not.toBeInTheDocument()
  })

  it('FR446_route_release_query_is_ignored: engine projects have no release versions, so ?release changes nothing', async () => {
    // FR-62's read-only release view was an SDLC Pipeline tab state; engine projects (FR-446) have no release versions.
    const { project } = memberOf('owner', coach())
    seedReleaseVersions(project, { released: '1.1.0', development: '1.2.0' })
    await openRoute(`${runsPath(project.id)}?release=1.1.0`)
    expect(await screen.findByRole('button', { name: 'Start run' })).toBeInTheDocument()
    expect(triggersItem()).toBeInTheDocument()
  })

  it('FR366_route_admin_who_is_not_a_member_acts_as_owner', async () => {
    signInAs({ email: 'root@example.com', name: 'Root', systemRole: 'admin' })
    const project = seedEngineProject('coach', { members: [] })
    await openRoute(runsPath(project.id))
    expect(await screen.findByRole('button', { name: 'Start run' })).toBeInTheDocument()
    expect(triggersItem()).toBeInTheDocument()
    await renderRoute(`/engine/${project.id}/triggers`)
    expect(await screen.findByRole('region', { name: 'Schedules and webhooks' })).toBeInTheDocument()
  })
})
