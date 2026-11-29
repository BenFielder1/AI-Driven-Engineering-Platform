import { screen, waitFor, within, type BoundFunctions, type queries } from '@testing-library/react'
import { http } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'

import type { ProjectRole } from '../../lib/permissions'
import { runControlDb } from '../../mocks/handlers/engine-run-control'
import { outcomesFixtureDefinition, seedDeclaredOutcome, seedOutcomesRun } from '../../mocks/handlers/outcomes'
import { seedCoachRun } from '../../mocks/handlers/pipeline-seeds'
import { pipelinesDb, type StoredPipelineRun } from '../../mocks/handlers/pipeline-store'
import { problem } from '../../mocks/handlers/problem'
import type { StoredProject } from '../../mocks/handlers/projects'
import { server } from '../../mocks/server'
import { installRunControlMocks, memberOf, renderPipeline } from '../run-control/pipeline-harness.test-utils'

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions.push(outcomesFixtureDefinition)
})

async function renderAs(role: ProjectRole, seed: (project: StoredProject) => StoredPipelineRun = (p) => seedOutcomesRun(p)) {
  const { project, access } = memberOf(role)
  const stored = seed(project)
  const utils = await renderPipeline(project.id, access)
  const panel = await screen.findByRole('region', { name: 'Outcomes' })
  return { ...utils, stored, panel: within(panel) }
}

/** One metric's entry in the panel, by its declared title. */
type Scope = BoundFunctions<typeof queries>

async function metric(panel: Scope, title: string) {
  return within(await panel.findByRole('listitem', { name: title }))
}

/** The `<dd>` after the `<dt>` named `term`. */
function valueOf(item: Scope, term: string): string | null {
  return item.getByText(term, { selector: 'dt' }).nextElementSibling?.textContent ?? null
}

const yes = { metric: 'interview', kind: 'probability_brier' as const, value: 1, prediction: 0.7, score: 0.09 }

describe('FR-375: the Outcomes panel', () => {
  it('FR375_metrics_render_from_the_definition: titles, Not recorded, and a number metric', async () => {
    const { panel } = await renderAs('viewer')
    const interview = await metric(panel, 'Got an interview')
    expect(valueOf(interview, 'Outcome')).toBe('Not recorded')
    expect(interview.queryByText('Prediction')).not.toBeInTheDocument()
    expect(valueOf(await metric(panel, 'Offers received'), 'Value')).toBe('Not recorded')
  })

  it('FR375_recorded_yes_shows_prediction_0.7_and_score_0.09', async () => {
    const { panel } = await renderAs('viewer', (p) => {
      const stored = seedOutcomesRun(p)
      seedDeclaredOutcome(stored, yes)
      seedDeclaredOutcome(stored, { metric: 'offers', kind: 'number', value: 2, score: 2, note: 'Two offers' })
      return stored
    })
    const interview = await metric(panel, 'Got an interview')
    expect(valueOf(interview, 'Outcome')).toBe('Yes')
    expect(valueOf(interview, 'Prediction')).toBe('0.7')
    expect(valueOf(interview, 'Brier score')).toBe('0.09')
    const offers = await metric(panel, 'Offers received')
    expect(valueOf(offers, 'Value')).toBe('2')
    expect(valueOf(offers, 'Note')).toBe('Two offers')
  })

  it('FR375_changing_yes_to_no_shows_0.49 and supersedes the earlier score (§4.83)', async () => {
    const { panel, user, stored } = await renderAs('contributor', (p) => {
      const s = seedOutcomesRun(p, { status: 'completed' })
      seedDeclaredOutcome(s, yes)
      return s
    })
    const interview = await metric(panel, 'Got an interview')
    await user.click(await interview.findByRole('button', { name: 'Change Got an interview' }))
    const form = within(interview.getByRole('form', { name: 'Record Got an interview' }))
    expect(form.getByRole('radio', { name: 'Yes' })).toBeChecked()
    await user.click(form.getByRole('radio', { name: 'No' }))
    await user.type(form.getByRole('textbox', { name: 'Note (optional)' }), 'Rejected by email')
    await user.click(form.getByRole('button', { name: 'Save' }))

    await waitFor(() => {
      expect(valueOf(interview, 'Outcome')).toBe('No')
    })
    expect(valueOf(interview, 'Brier score')).toBe('0.49')
    expect(valueOf(interview, 'Prediction')).toBe('0.7')
    expect(valueOf(interview, 'Note')).toBe('Rejected by email')
    const scores = pipelinesDb.outcomes.filter((s) => s.pipelineRunId === stored.run.id)
    expect(scores.map((s) => [s.value, s.supersededAt === null])).toEqual([
      [1, false],
      [0, true],
    ])
    expect(await screen.findByText('Got an interview recorded.')).toBeInTheDocument()
  })

  it('FR375_number_metric_takes_a_number_and_validates_it', async () => {
    const { panel, user } = await renderAs('owner')
    const offers = await metric(panel, 'Offers received')
    await user.click(await offers.findByRole('button', { name: 'Record Offers received' }))
    const input = offers.getByRole('textbox', { name: 'Offers received' })
    await user.type(input, 'two')
    await user.click(offers.getByRole('button', { name: 'Save' }))
    expect(await offers.findByText('Enter a number, such as 3 or 2.5.')).toBeInTheDocument()
    await user.clear(input)
    await user.type(input, '3')
    await user.click(offers.getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(valueOf(offers, 'Value')).toBe('3')
    })
    expect(offers.queryByText('Brier score')).not.toBeInTheDocument()
  })

  it('FR375_viewer_has_no_change_control', async () => {
    const { panel } = await renderAs('viewer', (p) => {
      const s = seedOutcomesRun(p)
      seedDeclaredOutcome(s, yes)
      return s
    })
    await metric(panel, 'Got an interview')
    expect(panel.queryByRole('button', { name: /^(Change|Record) / })).not.toBeInTheDocument()
  })

  it('FR375_target_missing_shows_the_shared_copy', async () => {
    const { panel, user } = await renderAs('contributor', (p) => seedOutcomesRun(p, { assessed: false }))
    const interview = await metric(panel, 'Got an interview')
    await user.click(await interview.findByRole('button', { name: 'Record Got an interview' }))
    await user.click(interview.getByRole('radio', { name: 'Yes' }))
    await user.click(interview.getByRole('button', { name: 'Save' }))
    expect(await interview.findByRole('alert')).toHaveTextContent("This run didn't get far enough to record that outcome.")
    expect(valueOf(interview, 'Outcome')).toBe('Not recorded')
  })

  it('FR375_concurrent_record_conflict_shows_the_shared_copy', async () => {
    server.use(http.post('*/api/pipeline-runs/:runId/outcomes', () => problem(409, 'CONFLICT', 'Recorded at the same time.')))
    const { panel, user } = await renderAs('contributor')
    const interview = await metric(panel, 'Got an interview')
    await user.click(await interview.findByRole('button', { name: 'Record Got an interview' }))
    await user.click(interview.getByRole('radio', { name: 'No' }))
    await user.click(interview.getByRole('button', { name: 'Save' }))
    expect(await interview.findByRole('alert')).toHaveTextContent('Someone recorded this outcome at the same time.')
  })

  it('FR375_pipeline_without_outcomes_shows_no_panel', async () => {
    const { project, access } = memberOf('owner')
    seedCoachRun(project)
    await renderPipeline(project.id, access)
    await screen.findByTestId('run-summary')
    await screen.findByRole('region', { name: 'Stages' })
    expect(screen.queryByRole('region', { name: 'Outcomes' })).not.toBeInTheDocument()
  })
})
