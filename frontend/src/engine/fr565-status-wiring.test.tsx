import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import type { ProjectRole } from '../lib/permissions'
import { seedUser, signInAs } from '../mocks/handlers/auth'
import { seedFixtureRun } from '../mocks/handlers/pipeline-seeds'
import { renderRoute } from '../test/render'
import type { GateInboxItem, PipelineDefinition, RunGate } from './api/types'
import { inboxCanAct } from './components/gate-inbox-row'
import { runCanAct } from './components/run-gates'
import { ROUTE_TESTS, runsPath, seedEngineProject, waitForRuns } from './engine-routes.test-utils'

/** FR-565, §4.127: "can act" is wired from what the page knows about the viewer. */

const gate = (overrides: Partial<RunGate> = {}): RunGate => ({ id: 'g1', type: 'report_approval', status: 'pending', ...overrides }) as RunGate
const definition = { stages: [{ id: 'summarise', gate: { type: 'report_approval' } }] } as unknown as PipelineDefinition
const item = (canDecide: boolean, projectKind: GateInboxItem['projectKind']) => ({ gate: gate(), canDecide, projectKind }) as GateInboxItem

describe('FR-565: can act', () => {
  it('FR565_inbox_can_act: the inbox row acts on canDecide, never for an app gate (decided through the consumer API)', () => {
    expect(inboxCanAct(item(true, 'engine'))).toBe(true)
    expect(inboxCanAct(item(true, 'sdlc'))).toBe(true)
    expect(inboxCanAct(item(false, 'engine'))).toBe(false)
    expect(inboxCanAct(item(true, 'app'))).toBe(false)
  })

  it('FR565_run_can_act: an Owner with a gate to decide here; input by the Submit input rule; nothing otherwise', () => {
    const owner = { role: 'owner' as const, userId: 'u' }
    const viewer = { role: 'viewer' as const, userId: 'u' }
    const waiting = { status: 'waiting_on_gate' }
    expect(runCanAct(waiting, [gate()], definition, owner, false)).toBe(true)
    expect(runCanAct(waiting, [gate()], definition, viewer, false)).toBe(false)
    // A gate type no stage declares, with no payload, is decided on the project page, not here.
    expect(runCanAct(waiting, [gate({ type: 'other' })], definition, owner, false)).toBe(false)
    expect(runCanAct(waiting, [gate({ status: 'approved' })], definition, owner, false)).toBe(false)
    expect(runCanAct({ status: 'waiting_on_input' }, [], definition, viewer, true)).toBe(true)
    expect(runCanAct({ status: 'waiting_on_input' }, [], definition, owner, false)).toBe(false)
    expect(runCanAct({ status: 'running' }, [gate()], definition, owner, true)).toBe(false)
  })
})

async function openRunAs(role: ProjectRole) {
  // The first seeded user is an admin (who acts as Owner), so one is seeded before the member.
  seedUser({ email: 'admin@example.com', name: 'Admin' })
  const user = signInAs({ email: 'member@example.com', name: 'Member' })
  const project = seedEngineProject('fixture', { members: [{ userId: user.id, role }] })
  seedFixtureRun(project)
  await renderRoute(runsPath(project.id))
  await waitForRuns()
  return within(await screen.findByTestId('run-summary'))
}

describe('FR-565 acceptance: a run waiting on a gate', ROUTE_TESTS, () => {
  it('FR565_run_viewer: a Viewer reads "Waiting for approval", neutral', async () => {
    const summary = await openRunAs('viewer')
    const badge = await summary.findByText('Waiting for approval')
    expect(badge).toHaveAttribute('data-tone', 'neutral')
    expect(summary.queryByText('Waiting for you')).not.toBeInTheDocument()
  })

  it('FR565_run_owner: an Owner who can decide reads "Waiting for you", filled with a hand icon', async () => {
    const summary = await openRunAs('owner')
    const badge = await summary.findByText('Waiting for you')
    expect(badge).toHaveAttribute('data-tone', 'filled')
    expect(badge.querySelector('[data-icon="hand"]')).not.toBeNull()
  })
})
