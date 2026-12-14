import { screen, within } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import type { GateInboxItem } from '../../engine/api/types'
import { seedUser, signInAs } from '../../mocks/handlers/auth'
import { seedFixtureRun } from '../../mocks/handlers/pipeline-seeds'
import { seedEngineProject, seedProject } from '../../mocks/handlers/projects'
import { server } from '../../mocks/server'
import { renderRoute } from '../../test/render'
import { waitingCountText, waitingForYou, WAITING_SHOWN } from './waiting-api'

let n = 0
function item(createdAt: string, overrides: Partial<GateInboxItem> = {}): GateInboxItem {
  n += 1
  const id = `00000000-0000-7000-8000-${String(n).padStart(12, '0')}`
  return {
    gate: {
      id,
      runId: id,
      projectId: 'p1',
      type: 'report_approval',
      title: `Gate ${String(n)}`,
      stageId: 'summarise',
      status: 'pending',
      artifactId: null,
      artifactKey: null,
      artifactVersion: null,
      createdAt,
      decidedAt: null,
      decidedByUserId: null,
      comment: null,
      decision: null,
      targetCheckpoint: null,
      overdue: false,
      description: null,
    },
    projectName: 'Inventory tracker',
    projectKind: 'engine',
    pipelineId: 'fixture-review',
    pipelineTitle: 'Fixture review',
    canDecide: true,
    ...overrides,
  }
}

/** The user is `role` on "Morning runs", an engine project whose fixture run waits on its report approval. */
function seedWaiting(role: 'owner' | 'viewer') {
  const owner = seedUser({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const members = role === 'owner' ? [{ userId: me.id, role }] : [{ userId: me.id, role }, { userId: owner.id, role: 'owner' as const }]
  const project = seedEngineProject({ name: 'Morning runs', packId: 'coach', members })
  seedFixtureRun(project)
  return project
}

const gatesLink = () => within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: /^Gates/ })

describe('FR-566: Home leads with what needs you', () => {
  it('FR566_waiting_rule: only gates the viewer can act on, oldest first, at most five', () => {
    const items = [
      item('2026-12-05T10:00:00Z'),
      item('2026-12-01T10:00:00Z', { canDecide: false }),
      item('2026-12-02T10:00:00Z'),
      item('2026-12-03T10:00:00Z', { projectKind: 'app' }),
      item('2026-12-04T10:00:00Z'),
      item('2026-12-06T10:00:00Z'),
      item('2026-12-07T10:00:00Z'),
      item('2026-12-08T10:00:00Z'),
      item('2026-12-09T10:00:00Z'),
    ]
    const waiting = waitingForYou(items)
    expect(waiting.count).toBe(7)
    expect(waiting.items).toHaveLength(WAITING_SHOWN)
    expect(waiting.items.map((i) => i.gate.createdAt.slice(0, 10))).toEqual(['2026-12-02', '2026-12-04', '2026-12-05', '2026-12-06', '2026-12-07'])
  })

  it('FR566_count_text: the number, and "99+" above 99', () => {
    expect(waitingCountText(1)).toBe('1')
    expect(waitingCountText(99)).toBe('99')
    expect(waitingCountText(100)).toBe('99+')
  })

  it('FR566_home_first: an Owner sees the gate first on Home, with project, run, stage, waiting time and the inbox link', async () => {
    seedWaiting('owner')
    await renderRoute('/home')
    const waiting = await screen.findByRole('region', { name: 'Waiting for you' })
    expect(screen.getAllByRole('region')[0]).toBe(waiting)
    const row = await within(waiting).findByTestId('waiting-item')
    expect(row).toHaveTextContent('Morning runs')
    expect(row).toHaveTextContent('Waiting for you')
    expect(within(row).getByText('Stage')).toBeInTheDocument()
    expect(within(row).getByText(/^Waiting/, { selector: 'p' })).toBeInTheDocument()
    expect(within(row).getByRole('link', { name: /in Morning runs/ })).toHaveAttribute('href', expect.stringMatching(/^\/engine\/.+\/runs\/.+/))
    expect(within(waiting).getByRole('link', { name: 'Open the gate inbox' })).toHaveAttribute('href', '/gates')
    // The Gates nav item counts it, in its accessible name too.
    expect(await within(screen.getByRole('navigation', { name: 'Main' })).findByRole('link', { name: 'Gates, 1 waiting for you' })).toBeInTheDocument()
    expect(screen.getAllByTestId('nav-gates-badge')[0]).toHaveTextContent('1')
  })

  it('FR566_nothing_waiting: a Viewer reads "Nothing needs you right now", the latest runs, and no Gates count', async () => {
    seedWaiting('viewer')
    await renderRoute('/home')
    const waiting = await screen.findByRole('region', { name: 'Waiting for you' })
    expect(await within(waiting).findByText('Nothing needs you right now.')).toBeInTheDocument()
    const latest = await within(waiting).findByRole('list', { name: 'Latest runs' })
    expect(within(latest).getAllByRole('listitem')).toHaveLength(1)
    expect(within(latest).getByText('Waiting for approval')).toBeInTheDocument()
    expect(gatesLink()).toHaveAccessibleName('Gates')
    expect(screen.queryByTestId('nav-gates-badge')).not.toBeInTheDocument()
  })

  it('FR566_count_99_plus: above 99 the badge reads "99+", Home lists five and points to the rest', async () => {
    signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
    seedProject({ name: 'Inventory tracker' })
    const many = Array.from({ length: 120 }, (_, i) => item(new Date(Date.UTC(2026, 10, 1, 0, i)).toISOString()))
    server.use(
      http.get('*/api/pipeline-gates', () => HttpResponse.json<Schemas['PipelineGateInboxPageDto']>({ items: many, next: null })),
      http.get('*/api/pipeline-runs/:runId', () => HttpResponse.json({}, { status: 404 })),
    )
    await renderRoute('/home')
    const waiting = await screen.findByRole('region', { name: 'Waiting for you' })
    expect(await within(waiting).findAllByTestId('waiting-item')).toHaveLength(WAITING_SHOWN)
    expect(within(waiting).getByText(/And 115 more/)).toBeInTheDocument()
    expect(await within(screen.getByRole('navigation', { name: 'Main' })).findByRole('link', { name: 'Gates, more than 99 waiting for you' })).toBeInTheDocument()
    expect(screen.getAllByTestId('nav-gates-badge')[0]).toHaveTextContent('99+')
  })
})
