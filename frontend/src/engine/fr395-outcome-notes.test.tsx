import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../mocks/handlers/auth'
import { addTimelineItems, constructDefinitions, seedVariantsRun } from '../mocks/handlers/engine-constructs'
import { renderRoute } from '../test/render'
import type { TimelineItem } from './api/types'
import { definitionLabels } from './labels'
import { describeEntry, outcomeNoteText } from './timeline-text'
import { ROUTE_TESTS, runsPath, seedEngineProject } from './engine-routes.test-utils'

const note = 'OUTCOME_TARGET_MISSING: direction_20d: the propose stage has no current output'

describe('FR-395, D-0.9.0-25: skipped declared outcomes on a stage entry', ROUTE_TESTS, () => {
  it('FR395_outcome_notes_are_warnings_not_veto_findings', () => {
    const labels = definitionLabels(constructDefinitions[0])
    const text = describeEntry(
      { id: 'x', at: '2026-12-01T10:00:00Z', kind: 'stage_entered', stageId: 'bull', outcome: 'completed', outcomeNotes: [note] } satisfies TimelineItem,
      labels,
    )
    expect(text.warnings).toEqual(['direction_20d: the propose stage has no current output'])
    expect(text.flag).toBeUndefined()
    expect(text.note).toBeNull()
    expect(outcomeNoteText('something else')).toBe('something else')
  })

  it('FR395_timeline_shows_outcome_notes_as_a_neutral_note', async () => {
    signInAs()
    const project = seedEngineProject('fixtures')
    const stored = seedVariantsRun(project)
    addTimelineItems(stored, [
      { kind: 'stage_entered', stageId: 'tagline', iteration: 1, checkpoint: 1, exitedAt: '2026-11-01T12:00:00.000Z', outcome: 'completed', outcomeNotes: [note] },
    ])
    await renderRoute(runsPath(project.id, stored.run.id))
    const timeline = within(await screen.findByRole('region', { name: 'Timeline' }))
    const warning = await timeline.findByRole('note', { name: 'Outcomes not recorded' })
    expect(warning).toHaveTextContent('direction_20d: the propose stage has no current output')
    expect(warning).not.toHaveTextContent('OUTCOME_TARGET_MISSING')
    expect(timeline.queryByText('Vetoed')).not.toBeInTheDocument()
    expect(timeline.queryByText(/Veto findings/)).not.toBeInTheDocument()
  })
})
