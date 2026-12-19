import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { buildRunIdOf } from '../../mocks/handlers/build-run-registry'
import { signInAs } from '../../mocks/handlers/auth'
import { lockArtifact, seedGate } from '../../mocks/handlers/lifecycle'
import { seedApprovalLink } from '../../mocks/handlers/notifications'
import { seedProject, type StoredProject } from '../../mocks/handlers/projects'
import { server } from '../../mocks/server'
import { THEMES, axeViolations, setTheme } from '../../test/axe'
import { openOverview } from '../../test/overview'
import { requestsTo } from '../../test/project-settings'
import { renderRoute } from '../../test/render'

/** A Build project in Specification whose Owner (the signed-in user) has a pending spec approval. */
function seedSpecGate() {
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const project = seedProject({ name: 'Inventory tracker', currentPhase: 'specification', members: [{ userId: me.id, role: 'owner' }] })
  lockArtifact(project, 'technical_specification')
  const gate = seedGate(project, { type: 'spec_approval' })
  return { project, gate, runId: buildRunIdOf(project, gate.releaseVersionId) }
}

const decisionPath = (runId: string, gateId: string) => `/api/pipeline-runs/${runId}/gates/${gateId}/approve`

/** The outcome the three ways of approving must share: the gate, the phase and the request that recorded it. */
function outcome(project: StoredProject, gateId: string, runId: string) {
  const gate = project.gates.find((g) => g.id === gateId)
  return { status: gate?.status, phase: project.currentPhase, requests: requestsTo('POST', decisionPath(runId, gateId)).length }
}

describe('FR-611: Build gates use the engine run gate routes', () => {
  it('FR611_overview_run_route: approving on the Overview posts to the gate’s run route and moves the phase', async () => {
    const { project, gate, runId } = seedSpecGate()
    const { user } = await openOverview(project)
    const list = screen.getByRole('list', { name: 'Pending gates' })
    const item = within(list).getByRole('heading', { name: 'Specification approval' }).closest('li') as HTMLElement
    await user.click(within(item).getByRole('button', { name: 'Approve' }))
    const dialog = await screen.findByRole('dialog', { name: 'Approve specification approval?' })
    await user.click(within(dialog).getByRole('button', { name: 'Approve' }))

    expect(await screen.findByText('Specification approval approved.')).toBeInTheDocument()
    expect(outcome(project, gate.id, runId)).toEqual({ status: 'approved', phase: 'planning', requests: 1 })
  })

  it('FR611_inbox_same_outcome: the gate inbox lists the Build gate, and approving it there has the same outcome', async () => {
    const { project, gate, runId } = seedSpecGate()
    await renderRoute('/gates')
    const user = userEvent.setup()
    const row = await waitFor(() => {
      const found = screen.getAllByTestId('gate-inbox-row').find((li) => li.querySelector('h2')?.textContent === 'Specification approval')
      if (!found) {
        throw new Error('No Build gate row')
      }
      return found
    })
    expect(within(row).getAllByText('Inventory tracker', { exact: false }).length).toBeGreaterThan(0)
    await user.click(await within(row).findByRole('button', { name: 'Approve' }))
    const dialog = await screen.findByRole('dialog', { name: 'Approve specification approval?' })
    await user.click(within(dialog).getByRole('button', { name: 'Approve' }))

    await waitFor(() => {
      expect(outcome(project, gate.id, runId)).toEqual({ status: 'approved', phase: 'planning', requests: 1 })
    })
  })

  it('FR611_link_same_gate: an approval link decides the same gate and returns the run’s gate', async () => {
    const { project, gate } = seedSpecGate()
    const link = seedApprovalLink({ gateId: gate.id, projectId: project.id })
    await renderRoute(`/approvals/${link.token}`)
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Confirm approval' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Specification approval approved' })).toBeInTheDocument()
    expect(project.gates.find((g) => g.id === gate.id)?.status).toBe('approved')
  })

  it('FR611_one_gate_read: the Overview reads every gate of every version in one request, never per run', async () => {
    const { project } = seedSpecGate()
    const reads = { project: 0, perRun: 0 }
    server.use(
      http.get('*/api/projects/:id/pipeline-gates', () => {
        reads.project += 1
        return undefined
      }),
      http.get('*/api/pipeline-runs/:runId/gates', () => {
        reads.perRun += 1
        return undefined
      }),
    )
    await openOverview(project)
    await screen.findByRole('list', { name: 'Pending gates' })
    expect(reads).toEqual({ project: 1, perRun: 0 })
  })

  it.each(THEMES)('FR611_axe_inbox: the inbox with a Build gate has no axe violations (%s theme)', async (theme) => {
    setTheme(theme)
    seedSpecGate()
    const { container } = await renderRoute('/gates')
    await screen.findAllByTestId('gate-inbox-row')
    expect(await axeViolations(container)).toEqual([])
    setTheme('light')
  })
})
