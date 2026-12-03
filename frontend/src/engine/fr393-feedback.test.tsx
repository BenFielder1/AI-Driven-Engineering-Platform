import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../mocks/handlers/auth'
import { addTimelineItems, constructDefinitions, seedVariantsRun } from '../mocks/handlers/engine-constructs'
import { renderRoute } from '../test/render'
import type { TimelineItem } from './api/types'
import { definitionLabels } from './labels'
import { describeEntry, splitFeedback } from './timeline-text'
import { ROUTE_TESTS, runsPath, seedEngineProject } from './engine-routes.test-utils'

const route = 'Sent back by edit (route)\nSource s2 is from 2019; find newer data'
const veto = 'Vetoed at propose\nK1: size 8% > 5%\nK2: sector over 30%'
const gate = 'The reviewer rejected the cv_review gate:\nLead with the platform work.'

const run = (feedback: string | null): TimelineItem => ({
  id: 'x',
  at: '2026-12-01T10:00:00Z',
  kind: 'agent_run',
  stageId: 'tagline',
  agentKey: 'writer',
  agentRunStatus: 'succeeded',
  feedback,
})

async function openWithFeedback(feedback: string | null) {
  signInAs()
  const project = seedEngineProject('fixtures')
  const stored = seedVariantsRun(project)
  addTimelineItems(stored, [{ kind: 'agent_run', stageId: 'tagline', agentKey: 'writer', agentRunStatus: 'succeeded', feedback }])
  await renderRoute(runsPath(project.id, stored.run.id))
  const timeline = within(await screen.findByRole('region', { name: 'Timeline' }))
  await timeline.findByText('writer run in Tagline', { exact: false })
  return timeline
}

describe('FR-393: feedback on a re-entered attempt', ROUTE_TESTS, () => {
  it('FR393_feedback_splits_into_cause_and_body', () => {
    expect(splitFeedback(route)).toEqual({ cause: 'Sent back by edit (route)', body: 'Source s2 is from 2019; find newer data', vetoCause: false })
    expect(splitFeedback(veto)).toEqual({ cause: 'Vetoed at propose', body: 'K1: size 8% > 5%\nK2: sector over 30%', vetoCause: true })
    expect(splitFeedback('Sent back by edit with no reason.')).toEqual({ cause: 'Sent back by edit with no reason.', body: '', vetoCause: false })
    expect(splitFeedback(null)).toBeUndefined()
    expect(splitFeedback('  ')).toBeUndefined()
    const labels = definitionLabels(constructDefinitions[0])
    // The vetoed flag still reads only veto findings, never agent feedback.
    expect(describeEntry(run(veto), labels).flag).toBeUndefined()
    expect(describeEntry(run(null), labels).feedback).toBeUndefined()
  })

  it('FR393_route_feedback_shows_the_cause_and_reason', async () => {
    const timeline = await openWithFeedback(route)
    const block = timeline.getByRole('note', { name: 'Feedback given to this attempt' })
    expect(within(block).getByText('Sent back by edit (route)')).toBeInTheDocument()
    expect(within(block).getByText('Source s2 is from 2019; find newer data').tagName).toBe('PRE')
    expect(timeline.queryByText('Vetoed')).not.toBeInTheDocument()
  })

  it('FR393_veto_feedback_shows_the_findings_one_per_line', async () => {
    const timeline = await openWithFeedback(veto)
    const block = timeline.getByRole('note', { name: 'Feedback given to this attempt' })
    expect(within(block).getByText('Vetoed at propose')).toBeInTheDocument()
    expect(block.querySelector('pre')?.textContent).toBe('K1: size 8% > 5%\nK2: sector over 30%')
  })

  it('FR393_gate_rejection_feedback_is_shown_generically', async () => {
    const timeline = await openWithFeedback(gate)
    const block = timeline.getByRole('note', { name: 'Feedback given to this attempt' })
    expect(within(block).getByText('The reviewer rejected the cv_review gate:')).toBeInTheDocument()
    expect(within(block).getByText('Lead with the platform work.')).toBeInTheDocument()
  })

  it('FR393_null_feedback_shows_no_block', async () => {
    const timeline = await openWithFeedback(null)
    expect(timeline.queryByRole('note', { name: 'Feedback given to this attempt' })).not.toBeInTheDocument()
  })
})
