import { screen, within, type BoundFunctions, type queries } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { nextId, signInAs } from '../../mocks/handlers/auth'
import { addTimelineItems, seedCallsimRun } from '../../mocks/handlers/engine-constructs'
import type { StoredPipelineRun } from '../../mocks/handlers/pipeline-store'
import { renderRoute } from '../../test/render'
import type { RunFollowUp, RunFollowUpCheck } from '../api/types'
import { followUpLabel } from '../labels'
import { ROUTE_TESTS, runsPath, seedEngineProject } from '../engine-routes.test-utils'

/** §4.88's example: completed 2026-12-01 10:00Z, `every: 1d`, `for: 3d`; check n is due n days later. */
const due = (n: number) => `2026-12-0${String(1 + n)}T10:00:00.000Z`

function check(n: number, outcome: string | null, running = false): RunFollowUpCheck {
  return {
    check: n,
    label: `followup:1d#${String(n)}`,
    dueAt: due(n),
    stageExecutionId: nextId(),
    enteredAt: due(n).replace('10:00:00', '10:00:05'),
    exitedAt: running ? null : due(n).replace('10:00:00', '10:01:00'),
    outcome: running ? null : outcome,
  }
}

/** A repeating follow-up row (the row itself is check 1), as the run DTO carries it. */
function repeating(checks: RunFollowUpCheck[], extra: Partial<RunFollowUp> = {}): RunFollowUp {
  const first = checks[0]
  return {
    stage: 'call_review',
    label: 'followup:1d#1',
    dueAt: due(1),
    stageExecutionId: first?.stageExecutionId ?? null,
    enteredAt: first?.enteredAt ?? null,
    exitedAt: first?.exitedAt ?? null,
    outcome: first?.outcome ?? null,
    checks,
    nextDueAt: null,
    endState: null,
    ...extra,
  }
}

async function openWith(followUps: (stored: StoredPipelineRun) => RunFollowUp[]) {
  signInAs()
  const project = seedEngineProject('fixtures')
  const stored = seedCallsimRun(project)
  stored.run.completedAt = '2026-12-01T10:00:00.000Z'
  stored.run.followUps = followUps(stored)
  await renderRoute(runsPath(project.id, stored.run.id))
  const section = within(await screen.findByTestId('run-follow-ups'))
  return { section, stored }
}

/** The table row of the follow-up whose row header contains `subtitle`. */
function rowOf(section: BoundFunctions<typeof queries>, subtitle: string) {
  const row = section.getAllByRole('row').find((r) => within(r).queryByRole('rowheader')?.textContent.includes(subtitle))
  if (!row) {
    throw new Error(`No row for ${subtitle}`)
  }
  return within(row)
}

describe('FR-394: repeating follow-ups in the run summary', ROUTE_TESTS, () => {
  it('FR394_checks_list_each_check_with_its_state_and_the_next_due_time', async () => {
    const { section } = await openWith(() => [repeating([check(1, 'waiting'), check(2, 'failed')], { nextDueAt: due(3) })])
    const row = rowOf(section, 'Every 1d')
    expect(row.getAllByRole('cell')[0]?.querySelector('time')).toHaveAttribute('dateTime', due(3))
    expect(row.getAllByRole('cell')[1]).toHaveTextContent('Next check scheduled')

    const checks = within(section.getByRole('list', { name: 'Call review: checks' }))
    const items = checks.getAllByRole('listitem')
    expect(items.map((li) => li.textContent)).toEqual([
      expect.stringMatching(/^Check 1: Not resolved yet due /),
      expect.stringMatching(/^Check 2: Failed due /),
    ])
    expect(items[1]?.querySelector('time')).toHaveAttribute('dateTime', due(2))
    const next = section.getByText(/^Next check due/)
    expect(next.querySelector('time')).toHaveAttribute('dateTime', due(3))
    expect(section.queryByText(/^Ended:/)).not.toBeInTheDocument()
  })

  it('FR394_followup_expired_reads_as_an_end_state', async () => {
    const { section } = await openWith(() => [
      repeating([check(1, 'waiting'), check(2, 'waiting'), check(3, 'followup_expired')], { endState: 'followup_expired' }),
    ])
    expect(rowOf(section, 'Every 1d').getAllByRole('cell')[1]).toHaveTextContent('Expired: the follow-up period ended before it completed')
    expect(section.getByText('Ended: Expired: the follow-up period ended before it completed')).toBeInTheDocument()
    expect(section.getByText('Not resolved; this was the last check')).toBeInTheDocument()
    expect(section.queryByText(/^Next check due/)).not.toBeInTheDocument()
  })

  it('FR394_followup_failed_end_state', async () => {
    const { section } = await openWith(() => [
      repeating([check(1, 'failed'), check(2, 'failed'), check(3, 'followup_failed')], { endState: 'followup_failed' }),
    ])
    expect(section.getByText('Ended: Stopped after 3 failed checks in a row')).toBeInTheDocument()
    expect(section.getByText('Failed; the third in a row')).toBeInTheDocument()
  })

  it('FR394_cancelled_end_state', async () => {
    const { section } = await openWith(() => [repeating([check(1, 'waiting')], { endState: 'cancelled' })])
    expect(section.getByText('Ended: Cancelled with the run')).toBeInTheDocument()
  })

  it('FR394_completed_end_state', async () => {
    const { section } = await openWith(() => [repeating([check(1, 'waiting'), check(2, 'completed')], { endState: 'completed' })])
    expect(rowOf(section, 'Every 1d').getAllByRole('cell')[1]).toHaveTextContent('Completed')
    expect(section.getByText('Ended: Completed')).toBeInTheDocument()
  })

  it('FR394_ran_check_without_next_due_time_waits_for_the_next_check', async () => {
    const { section } = await openWith(() => [repeating([check(1, 'waiting')])])
    expect(rowOf(section, 'Every 1d').getAllByRole('cell')[1]).toHaveTextContent('Waiting for the next check')
  })

  it('FR394_running_check_shows_as_running', async () => {
    const { section } = await openWith(() => [repeating([check(1, 'waiting'), check(2, null, true)])])
    expect(rowOf(section, 'Every 1d').getAllByRole('cell')[1]).toHaveTextContent('Check 2 running')
    expect(within(section.getByRole('list', { name: 'Call review: checks' })).getAllByRole('listitem')[1]).toHaveTextContent('Running')
  })

  it('FR394_one_off_follow_up_keeps_its_look_beside_a_repeating_one', async () => {
    const { section } = await openWith((stored) => [
      ...(stored.run.followUps ?? []),
      repeating([], { nextDueAt: due(1) }),
    ])
    const oneOff = rowOf(section, 'Follow-up after 1d')
    expect(oneOff.getAllByRole('cell')[1]).toHaveTextContent('Completed')
    expect(rowOf(section, 'Follow-up after 7d').getAllByRole('cell')[1]).toHaveTextContent('Scheduled')
    expect(section.getAllByTestId('follow-up-checks')).toHaveLength(1)
    expect(section.getByText('No checks have run yet.')).toBeInTheDocument()
  })

  it('FR394_timeline_labels_a_check_entry_as_Check_n', async () => {
    expect(followUpLabel('followup:1d#3')).toBe('Check 3 (every 1d)')
    expect(followUpLabel('followup:7d')).toBe('Follow-up after 7d')
    signInAs()
    const project = seedEngineProject('fixtures')
    const stored = seedCallsimRun(project)
    addTimelineItems(stored, [
      { kind: 'stage_entered', stageId: 'call_review', iteration: 1, checkpoint: 1, followUp: 'followup:1d#2', variant: 'followup:1d#2', outcome: 'waiting' },
    ])
    await renderRoute(runsPath(project.id, stored.run.id))
    const timeline = within(await screen.findByRole('region', { name: 'Timeline' }))
    expect(await timeline.findByText(/Check 2 \(every 1d\)/)).toBeInTheDocument()
  })
})
