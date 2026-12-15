import { describe, expect, it } from 'vitest'

import {
  agentRunStatus,
  engineRunStatus,
  executionStatus,
  gateStatus,
  lifecycleStatus,
  stageStatus,
  type Status,
  type StatusStyle,
} from './status'

/** FR-565: every row of the SPEC §4.127 table and its worked examples. */

const s = (word: string, style: StatusStyle, pulse = false): Status => ({ word, style, pulse })

describe('FR-565 §4.127: engine run', () => {
  it.each([
    ['active', s('Running', 'info', true)],
    ['running', s('Running', 'info', true)],
    ['completed', s('Done', 'success')],
    ['failed', s('Failed', 'destructive')],
    ['cancelled', s('Cancelled', 'neutral')],
  ] as const)('FR565_engine_run_%s', (value, expected) => {
    expect(engineRunStatus(value)).toEqual(expected)
    expect(engineRunStatus(value, true)).toEqual(expected)
  })

  it('FR565_engine_run_waiting_on_gate: Waiting for you (can act, filled) · Waiting for approval (neutral)', () => {
    expect(engineRunStatus('waiting_on_gate', true)).toEqual(s('Waiting for you', 'filled'))
    expect(engineRunStatus('waiting_on_gate', false)).toEqual(s('Waiting for approval', 'neutral'))
    expect(engineRunStatus('waiting_on_gate')).toEqual(s('Waiting for approval', 'neutral'))
  })

  it('FR565_engine_run_waiting_on_input: Waiting for you (can act, filled) · Waiting for input (neutral)', () => {
    expect(engineRunStatus('waiting_on_input', true)).toEqual(s('Waiting for you', 'filled'))
    expect(engineRunStatus('waiting_on_input', false)).toEqual(s('Waiting for input', 'neutral'))
  })
})

describe('FR-565 §4.127: stage / graph node', () => {
  it.each([
    ['pending', s('Not started', 'neutral')],
    ['active', s('Running', 'info', true)],
    ['completed', s('Done', 'success')],
    ['skipped', s('Skipped', 'neutral')],
    ['failed', s('Failed', 'destructive')],
    ['vetoed', s('Stopped by a rule', 'destructive')],
  ] as const)('FR565_stage_%s', (value, expected) => {
    expect(stageStatus(value)).toEqual(expected)
  })
})

describe('FR-565 §4.127: agent run', () => {
  it.each([
    ['queued', s('Queued', 'neutral')],
    ['running', s('Running', 'info', true)],
    ['succeeded', s('Done', 'success')],
    ['failed', s('Failed', 'destructive')],
    ['cancelled', s('Cancelled', 'neutral')],
  ] as const)('FR565_agent_run_%s', (value, expected) => {
    expect(agentRunStatus(value)).toEqual(expected)
  })
})

describe('FR-565 §4.127: gate', () => {
  it('FR565_gate_pending: Waiting for you (can act, filled) · Waiting for approval (neutral)', () => {
    expect(gateStatus('pending', true)).toEqual(s('Waiting for you', 'filled'))
    expect(gateStatus('pending', false)).toEqual(s('Waiting for approval', 'neutral'))
  })

  it.each([
    ['approved', s('Approved', 'success')],
    ['rejected', s('Rejected', 'destructive')],
    ['cancelled', s('Cancelled', 'neutral')],
  ] as const)('FR565_gate_%s', (value, expected) => {
    expect(gateStatus(value)).toEqual(expected)
    expect(gateStatus(value, true)).toEqual(expected)
  })
})

describe('FR-565 §4.127: Build execution', () => {
  it.each([
    ['idle', s('Not started', 'neutral')],
    ['running', s('Running', 'info', true)],
    ['paused', s('Paused', 'warning')],
    ['completed', s('Done', 'success')],
  ] as const)('FR565_execution_%s', (value, expected) => {
    expect(executionStatus(value)).toEqual(expected)
  })

  it('FR565_execution_blocked: Waiting for you (can act, filled) · Waiting for a decision (neutral)', () => {
    expect(executionStatus('blocked', true)).toEqual(s('Waiting for you', 'filled'))
    expect(executionStatus('blocked', false)).toEqual(s('Waiting for a decision', 'neutral'))
  })
})

describe('FR-565 §4.127: §4.31 lifecycle statuses', () => {
  it('FR565_lifecycle_locked: Locked, neutral', () => {
    expect(lifecycleStatus('locked')).toEqual(s('Locked', 'neutral'))
  })

  it('FR565_lifecycle_in_review: Waiting for you (can act) · Waiting for approval', () => {
    expect(lifecycleStatus('in_review', true)).toEqual(s('Waiting for you', 'filled'))
    expect(lifecycleStatus('in_review')).toEqual(s('Waiting for approval', 'neutral'))
  })

  it('FR565_lifecycle_others: Approved, Failed and Running keep their words', () => {
    expect(lifecycleStatus('approved')).toEqual(s('Approved', 'success'))
    expect(lifecycleStatus('failed')).toEqual(s('Failed', 'destructive'))
    expect(lifecycleStatus('running')).toEqual(s('Running', 'info', true))
  })
})

describe('FR-565 §4.127 worked examples', () => {
  it('FR565_example_viewer: a Viewer opens a run that is waiting_on_gate → "Waiting for approval", neutral', () => {
    const viewerCanAct = false
    expect(engineRunStatus('waiting_on_gate', viewerCanAct)).toEqual(s('Waiting for approval', 'neutral'))
  })

  it('FR565_example_owner: the project Owner opens the same run → "Waiting for you", filled', () => {
    const ownerCanAct = true
    expect(engineRunStatus('waiting_on_gate', ownerCanAct)).toEqual(s('Waiting for you', 'filled'))
  })

  it('FR565_example_consumer_app: an app run waiting on a gate, opened by its owner (decided through the consumer API) → "Waiting for approval"', () => {
    // The UI offers no decision on an app run, so the app owner can't act here.
    const uiOffersDecision = false
    expect(engineRunStatus('waiting_on_gate', uiOffersDecision)).toEqual(s('Waiting for approval', 'neutral'))
  })

  it('FR565_filled_only_waiting_for_you: no other word is ever filled', () => {
    const all: Status[] = [
      ...(['active', 'running', 'waiting_on_gate', 'waiting_on_input', 'completed', 'failed', 'cancelled'] as const).flatMap((v) => [
        engineRunStatus(v, true),
        engineRunStatus(v, false),
      ]),
      ...(['pending', 'active', 'completed', 'skipped', 'failed', 'vetoed'] as const).map(stageStatus),
      ...(['queued', 'running', 'succeeded', 'failed', 'cancelled'] as const).map(agentRunStatus),
      ...(['pending', 'approved', 'rejected', 'cancelled'] as const).flatMap((v) => [gateStatus(v, true), gateStatus(v, false)]),
      ...(['idle', 'running', 'paused', 'completed', 'blocked'] as const).flatMap((v) => [executionStatus(v, true), executionStatus(v, false)]),
      ...(['locked', 'in_review', 'approved', 'failed', 'running'] as const).flatMap((v) => [lifecycleStatus(v, true), lifecycleStatus(v, false)]),
    ]
    for (const status of all) {
      expect(status.style === 'filled', status.word).toBe(status.word === 'Waiting for you')
      expect(status.pulse, status.word).toBe(status.word === 'Running')
    }
  })
})
