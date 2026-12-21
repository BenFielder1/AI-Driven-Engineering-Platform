import { screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'

import { installRunControlMocks } from '../../../engine/run-control/pipeline-harness.test-utils'
import { nextId, signInAs } from '../../../mocks/handlers/auth'
import { seedCoachRun, seedFixtureRun } from '../../../mocks/handlers/pipeline-seeds'
import { problem } from '../../../mocks/handlers/problem'
import { seedProject } from '../../../mocks/handlers/projects'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { currentHref, renderRoute } from '../../../test/render'
import { engineMemberOf, openEngine } from './engine-project.test-utils'
import { nextStep } from './next-step'

beforeEach(() => {
  installRunControlMocks()
})

const region = (name: string) => screen.getByRole('region', { name })
const navItems = () => within(screen.getByRole('navigation', { name: 'Engine project sections' })).getAllByRole('link').map((l) => l.textContent)

describe('FR-446: engine project pages', () => {
  it('FR446_overview: shows the pack, the next step, the latest runs and the pending gates', async () => {
    const { project } = engineMemberOf('owner')
    const stored = seedCoachRun(project)
    await openEngine(`/engine/${project.id}`)

    expect(screen.getByRole('heading', { level: 1, name: 'Morning runs' })).toBeInTheDocument()
    expect(await screen.findByRole('heading', { level: 2, name: 'Overview' })).toBeInTheDocument()
    expect(within(region('Pack')).getByText('Official pack')).toBeInTheDocument()
    expect(await within(region('Pack')).findByText('Pipelines: Impulse coaching')).toBeInTheDocument()

    const next = await screen.findByRole('region', { name: 'Next step' })
    expect(next).toHaveTextContent('Impulse coaching')
    expect(next).toHaveTextContent('is waiting on a gate decision')
    expect(within(next).getByRole('link', { name: 'Open the run' })).toHaveAttribute('href', `/engine/${project.id}/runs/${stored.run.id}`)

    expect(within(region('Latest runs')).getByRole('link', { name: 'Impulse coaching' })).toHaveAttribute(
      'href',
      `/engine/${project.id}/runs/${stored.run.id}`,
    )
    const gates = within(region('Pending gates'))
    expect(await gates.findByRole('link', { name: 'Plan approval' })).toHaveAttribute('href', `/engine/${project.id}/runs/${stored.run.id}`)
    expect(document.title).toBe('Morning runs · Tevrin')
    // One nav: the sidebar's sections, as SDLC projects have; no tab bar under the header.
    // FR-624 (1.1.0): an official pack's project also has the Pack builder pages, edited as a project copy.
    expect(navItems()).toEqual([
      'Overview',
      'Runs',
      'Project artifacts',
      'Triggers',
      'Pack',
      'Settings',
      'Agents',
      'Artefact templates',
      'Tools',
      'Rules',
      'Flows',
      'Pipelines',
      'Publish',
    ])
    expect(screen.queryByRole('navigation', { name: 'Engine project' })).not.toBeInTheDocument()
    // FR-445: the header joins the project's live group.
    expect(screen.getByTestId('live-indicator')).toBeInTheDocument()
  })

  it('FR446_overview_empty: with no runs the next step is Start run', async () => {
    const { project } = engineMemberOf('contributor')
    await openEngine(`/engine/${project.id}`)
    const next = await screen.findByRole('region', { name: 'Next step' })
    expect(next).toHaveTextContent('No runs yet. Start one')
    expect(await within(next).findByRole('button', { name: 'Start run' })).toBeInTheDocument()
    expect(within(region('Pending gates')).getByText('No gates are waiting.')).toBeInTheDocument()
  })

  it('FR446_runs_in_url: the newest run shows at /runs, picking a run puts it in the path, replay links to it', async () => {
    const { project } = engineMemberOf('owner')
    const older = seedFixtureRun(project)
    seedCoachRun(project)
    const { user, router } = await openEngine(`/engine/${project.id}/runs`)

    expect(await screen.findByRole('heading', { level: 2, name: 'Runs' })).toBeInTheDocument()
    const summary = await screen.findByTestId('run-summary')
    expect(within(summary).getByRole('heading', { name: 'Impulse coaching' })).toBeInTheDocument()

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Run' }), older.run.id)
    await waitFor(() => {
      expect(currentHref(router)).toBe(`/engine/${project.id}/runs/${older.run.id}`)
    })
    expect(await within(await screen.findByTestId('run-summary')).findByRole('heading', { name: 'Fixture review' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Replay this run' })).toHaveAttribute('href', `/engine/${project.id}/runs/${older.run.id}/replay`)
    expect(document.title).toBe('Runs · Morning runs · Tevrin')
  })

  it('FR446_run_sections: stages, timeline, artifacts, prompt versions, feedback and project artifacts; no Triggers section', async () => {
    const { project } = engineMemberOf('owner')
    const stored = seedCoachRun(project)
    await openEngine(`/engine/${project.id}/runs/${stored.run.id}`)
    await screen.findByTestId('run-summary')
    for (const name of ['Run', 'Stages', 'Timeline', 'Artifacts', 'Prompt versions', 'Feedback']) {
      expect(screen.getByRole('region', { name })).toBeInTheDocument()
    }
    expect(await screen.findByRole('region', { name: 'Project artifacts' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Triggers' })).not.toBeInTheDocument()
  })

  it('FR446_unknown_run: an unknown run in the path says "Run not found" and links to the latest run', async () => {
    const { project } = engineMemberOf('owner')
    const latest = seedCoachRun(project)
    const { user, router } = await openEngine(`/engine/${project.id}/runs/${nextId()}`)
    expect(await screen.findByRole('heading', { level: 3, name: 'Run not found' })).toBeInTheDocument()
    await user.click(screen.getByRole('link', { name: 'Show the latest run' }))
    await waitFor(() => {
      expect(currentHref(router)).toBe(`/engine/${project.id}/runs/${latest.run.id}`)
    })
  })

  it('FR446_gate_owner_decides: an Owner approves the pending gate on the run page', async () => {
    const { project } = engineMemberOf('owner')
    const stored = seedCoachRun(project)
    const { user } = await openEngine(`/engine/${project.id}/runs/${stored.run.id}`)

    const gates = within(await screen.findByRole('region', { name: 'Pending gates' }))
    const row = gates.getByRole('listitem', { name: 'Plan approval' })
    // FR-567: the gate card says what it decides on.
    expect(row).toHaveTextContent('Decides on Plan draft v2')
    await user.click(within(row).getByRole('button', { name: 'Approve' }))
    const dialog = await screen.findByRole('dialog', { name: 'Approve plan approval?' })
    await user.click(within(dialog).getByRole('button', { name: 'Approve' }))
    await waitFor(() => {
      expect(screen.queryByRole('region', { name: 'Pending gates' })).not.toBeInTheDocument()
    })
    expect(stored.gates[0]?.status).toBe('approved')
  })

  it('FR446_gate_viewer_no_decide_control: a Viewer sees the gate without Approve or Reject', async () => {
    const { project } = engineMemberOf('viewer')
    const stored = seedCoachRun(project)
    await openEngine(`/engine/${project.id}/runs/${stored.run.id}`)
    const gates = within(await screen.findByRole('region', { name: 'Pending gates' }))
    expect(gates.getByRole('listitem', { name: 'Plan approval' })).toHaveTextContent('Only project Owners decide gates.')
    expect(gates.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument()
    expect(gates.queryByRole('button', { name: 'Reject' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Start run' })).not.toBeInTheDocument()
  })

  it('FR446_runs_empty: "No runs yet" with Start run for a Contributor', async () => {
    const { project } = engineMemberOf('contributor')
    await openEngine(`/engine/${project.id}/runs`)
    expect(await screen.findByRole('heading', { name: 'No runs yet' })).toBeInTheDocument()
    expect(screen.getByText(/Start one with Start run/)).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: 'Start run' })).toBeInTheDocument()
  })

  it('FR446_runs_error: a load error shows the error state with a retry', async () => {
    const { project } = engineMemberOf('owner')
    server.use(http.get('*/api/projects/:id/pipeline-runs', () => problem(500, 'UPSTREAM_ERROR', 'Boom')))
    await openEngine(`/engine/${project.id}/runs`)
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("The pipeline runs couldn't load")
    expect(within(alert).getByRole('button', { name: 'Try again' })).toBeInTheDocument()
  })

  it('FR446_replay: steps through the run, with a link back to it', async () => {
    const { project } = engineMemberOf('owner')
    const stored = seedCoachRun(project)
    await openEngine(`/engine/${project.id}/runs/${stored.run.id}/replay`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Replay' })).toBeInTheDocument()
    expect(await screen.findByRole('link', { name: 'Back to the run' })).toHaveAttribute('href', `/engine/${project.id}/runs/${stored.run.id}`)
    expect(document.title).toBe('Replay · Morning runs · Tevrin')
  })

  it('FR446_project_artifacts_page: lists the pack’s project artifacts', async () => {
    const { project } = engineMemberOf('owner')
    await openEngine(`/engine/${project.id}/artifacts`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Project artifacts' })).toBeInTheDocument()
    expect(await screen.findByText('Athlete profile')).toBeInTheDocument()
  })

  it('FR446_triggers: an Owner manages schedules and webhooks; a Contributor has no Triggers item and no controls', async () => {
    const { project } = engineMemberOf('owner')
    await openEngine(`/engine/${project.id}/triggers`)
    expect(await screen.findByRole('heading', { level: 4, name: 'Schedules' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 4, name: 'Webhooks' })).toBeInTheDocument()
  })

  it('FR446_triggers_contributor: no Triggers item, and the page says only Owners manage them', async () => {
    const { project } = engineMemberOf('contributor')
    await openEngine(`/engine/${project.id}/triggers`)
    expect(navItems()).not.toContain('Triggers')
    expect(await screen.findByRole('heading', { name: 'Only Owners manage triggers' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Schedules' })).not.toBeInTheDocument()
  })

  it.each([
    [403, 'FORBIDDEN'],
    [404, 'NOT_FOUND'],
  ] as const)('FR446_forbidden_is_not_found: a %s shows "Engine project not found"', async (status, code) => {
    const { project } = engineMemberOf('owner')
    server.use(http.get('*/api/projects/:id', () => problem(status, code, 'No')))
    await renderEngineNotFound(`/engine/${project.id}`)
  })

  it('FR446_sdlc_project_is_not_found: an SDLC project id under /engine is not found', async () => {
    signInAs()
    const project = seedProject({ name: 'Inventory tracker' })
    await renderEngineNotFound(`/engine/${project.id}/runs`)
  })

  it('FR446_a11y: the Runs page has no axe violations', async () => {
    const { project } = engineMemberOf('owner')
    seedCoachRun(project)
    const { container } = await openEngine(`/engine/${project.id}/runs`)
    await screen.findByRole('region', { name: 'Pending gates' })
    await within(region('Timeline')).findAllByRole('listitem')
    expect(await axeViolations(container)).toEqual([])
  })
})

async function renderEngineNotFound(path: string) {
  await renderRoute(path)
  expect(await screen.findByRole('heading', { level: 1, name: 'Engine project not found' })).toBeInTheDocument()
  expect(screen.getByRole('link', { name: 'Back to engine projects' })).toHaveAttribute('href', '/engine')
  expect(screen.queryByRole('navigation', { name: 'Engine project sections' })).not.toBeInTheDocument()
}

describe('FR-446: the next step', () => {
  const run = (status: Parameters<typeof nextStep>[0][number]['status'], id = nextId()) =>
    ({ id, status, pipelineTitle: 'P', startedAt: '2026-12-01T10:00:00Z' }) as Parameters<typeof nextStep>[0][number]

  it('FR446_next_step: gate, then input, then running, else start', () => {
    expect(nextStep([])).toEqual({ kind: 'start', latest: null })
    const done = run('completed')
    expect(nextStep([done])).toEqual({ kind: 'start', latest: done })
    const running = run('running')
    const input = run('waiting_on_input')
    const gate = run('waiting_on_gate')
    expect(nextStep([running, done]).kind).toBe('running')
    expect(nextStep([running, input]).kind).toBe('input')
    expect(nextStep([running, input, gate])).toEqual({ kind: 'gate', run: gate })
  })
})
