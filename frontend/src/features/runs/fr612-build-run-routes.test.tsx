import { screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { makeReleaseVersion, seedProject, type StoredProject } from '../../mocks/handlers/projects'
import { seedRun } from '../../mocks/handlers/runs'
import { server } from '../../mocks/server'
import { renderRoute } from '../../test/render'

/** A Build project at 0.2.0 (in development) after a released 0.1.0, with one agent run in each version. */
function seedTwoVersions(): { project: StoredProject; oldRunId: string } {
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const project = seedProject({ currentPhase: 'specification', members: [{ userId: me.id, role: 'owner' }] })
  const released = makeReleaseVersion({ version: '0.1.0', status: 'released', createdAt: '2026-08-01T10:00:00Z' })
  const current = makeReleaseVersion({ version: '0.2.0', status: 'in_development', createdAt: '2026-09-01T10:00:00Z' })
  project.releaseVersions = [released, current]
  const old = seedRun(project, { agent: 'idea_refinement', releaseVersionId: released.id })
  seedRun(project, { agent: 'spec_generator', releaseVersionId: current.id })
  return { project, oldRunId: old.id }
}

async function openRuns(project: StoredProject, query = '') {
  const utils = await renderRoute(`/build/${project.id}/runs${query}`)
  await screen.findByRole('heading', { name: 'Agent runs', hidden: true })
  await waitFor(() => {
    expect(screen.queryByText('Loading runs…')).not.toBeInTheDocument()
  })
  return utils
}

const agentButtons = () =>
  within(screen.getByRole('table', { name: /Agent runs, newest first/ }))
    .getAllByRole('button')
    .map((b) => b.textContent)

const wideMatchMedia = globalThis.matchMedia
beforeEach(() => {
  globalThis.matchMedia = (query: string) => {
    const list = wideMatchMedia(query)
    Object.defineProperty(list, 'matches', { value: query.includes('48rem') })
    return list
  }
})
afterEach(() => {
  globalThis.matchMedia = wideMatchMedia
})

describe('FR-612: the Agent runs page reads the release version’s run', () => {
  it('FR612_current_version_run: the page lists the agent runs of the current version’s run only', async () => {
    const { project } = seedTwoVersions()
    await openRuns(project)
    expect(agentButtons()).toEqual(['Spec generator'])
  })

  it('FR612_past_version_run: with ?release= the page lists that version’s run', async () => {
    const { project } = seedTwoVersions()
    await openRuns(project, '?release=0.1.0')
    await waitFor(() => {
      expect(agentButtons()).toEqual(['Idea refinement'])
    })
  })

  it('FR612_detail_any_version: a ?run= link to another version’s agent run still opens its details', async () => {
    const { project, oldRunId } = seedTwoVersions()
    await openRuns(project, `?run=${oldRunId}`)
    const dialog = await screen.findByRole('dialog', { name: 'Idea refinement run' })
    expect(await within(dialog).findByText('Refinement')).toBeInTheDocument()
  })

  it('FR612_detail_by_id: the drawer reads the agent run by its id, never run by run, and the version runs once', async () => {
    const { project, oldRunId } = seedTwoVersions()
    const reads = { byId: 0, perRun: 0, runs: 0 }
    server.use(
      http.get('*/api/agent-runs/:agentRunId', () => {
        reads.byId += 1
        return undefined
      }),
      http.get('*/api/pipeline-runs/:runId/agent-runs/:agentRunId', () => {
        reads.perRun += 1
        return undefined
      }),
      http.get('*/api/projects/:id/pipeline-runs', () => {
        reads.runs += 1
        return undefined
      }),
    )
    await openRuns(project, `?run=${oldRunId}`)
    const dialog = await screen.findByRole('dialog', { name: 'Idea refinement run' })
    await within(dialog).findByLabelText('Run output')
    // The drawer's parts share one query (each mount may refetch it); no per-run search.
    expect(reads.byId).toBeGreaterThan(0)
    expect({ perRun: reads.perRun, runs: reads.runs }).toEqual({ perRun: 0, runs: 1 })
  })

  it('FR612_error_state: an agent-runs failure shows the error state', async () => {
    const { project } = seedTwoVersions()
    server.use(http.get('*/api/pipeline-runs/:runId/agent-runs', () => problem(500, 'UPSTREAM_ERROR', 'boom')))
    await openRuns(project)
    expect(await screen.findByRole('alert')).toHaveTextContent("The runs couldn't load")
  })
})
