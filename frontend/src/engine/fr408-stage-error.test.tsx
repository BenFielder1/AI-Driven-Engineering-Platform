import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../mocks/handlers/auth'
import { addTimelineItems, seedVariantsRun } from '../mocks/handlers/engine-constructs'
import { renderRoute } from '../test/render'
import { stageErrorText } from './timeline-text'
import { ROUTE_TESTS, runsPath, seedEngineProject } from './engine-routes.test-utils'

async function openWithStageError(error: string | null) {
  signInAs()
  const project = seedEngineProject('fixtures')
  const stored = seedVariantsRun(project)
  addTimelineItems(stored, [{ kind: 'stage_entered', stageId: 'tagline', iteration: 2, checkpoint: 1, outcome: 'failed', error }])
  await renderRoute(runsPath(project.id, stored.run.id))
  const timeline = within(await screen.findByRole('region', { name: 'Timeline' }))
  await timeline.findByText(/entry 2/)
  return timeline
}

describe('§6 stage errors on the timeline (FR-408)', ROUTE_TESTS, () => {
  it('FR408_market_data_not_found_shows_the_copy_and_the_detail', async () => {
    const timeline = await openWithStageError('MARKET_DATA_NOT_FOUND: Polymarket has no market "will-it-rain".')
    const block = timeline.getByRole('group', { name: 'Stage error' })
    // FR-571: the stage error is a FailureCallout (what happened, what you can do), not an "Error" badge.
    expect(within(block).getByText('What happened')).toBeInTheDocument()
    expect(within(block).getByText("That market or symbol wasn't found.")).toBeInTheDocument()
    expect(within(block).getByText('Polymarket has no market "will-it-rain".')).toBeInTheDocument()
    expect(block).not.toHaveTextContent('MARKET_DATA_NOT_FOUND')
  })

  it('FR408_fanout_isolation_broken_is_mapped', () => {
    expect(stageErrorText("FANOUT_ISOLATION_BROKEN: Fan-out branch 'bull' of analysts was given branch 'bear''s output.")).toEqual({
      message: "A fan-out branch was stopped because its input contained another branch's output. Check the stage's context providers.",
      detail: "Fan-out branch 'bull' of analysts was given branch 'bear''s output.",
    })
  })

  it('FR408_unknown_code_is_shown_raw', async () => {
    expect(stageErrorText('SOMETHING_NEW: it broke')).toEqual({ message: 'SOMETHING_NEW: it broke', detail: null })
    expect(stageErrorText('The lease of worker w1 expired: retry later')).toEqual({ message: 'The lease of worker w1 expired: retry later', detail: null })
    const timeline = await openWithStageError('SOMETHING_NEW: it broke')
    expect(within(timeline.getByRole('group', { name: 'Stage error' })).getByText('SOMETHING_NEW: it broke')).toBeInTheDocument()
  })

  it('FR408_null_error_shows_nothing', async () => {
    expect(stageErrorText(null)).toBeUndefined()
    const timeline = await openWithStageError(null)
    expect(timeline.queryByRole('group', { name: 'Stage error' })).not.toBeInTheDocument()
  })
})
