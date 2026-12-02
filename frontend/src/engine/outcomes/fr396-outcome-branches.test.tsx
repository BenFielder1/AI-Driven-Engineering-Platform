import { screen, waitFor, within, type BoundFunctions, type queries } from '@testing-library/react'
import { beforeEach, describe, expect, it } from 'vitest'

import { runControlDb } from '../../mocks/handlers/engine-run-control'
import { forecastOutcomesFixtureDefinition, seedDeclaredOutcome, seedForecastOutcomesRun } from '../../mocks/handlers/outcomes'
import { pipelinesDb } from '../../mocks/handlers/pipeline-store'
import { installRunControlMocks, memberOf, renderPipeline } from '../run-control/pipeline-harness.test-utils'
import { currentBranchScores } from './outcomes-panel'

type Scope = BoundFunctions<typeof queries>

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions.push(forecastOutcomesFixtureDefinition)
})

/** The `<dd>` after the `<dt>` named `term`. */
function valueOf(item: Scope, term: string): string | null {
  return item.getByText(term, { selector: 'dt' }).nextElementSibling?.textContent ?? null
}

async function branchRows(panel: Scope) {
  const list = await panel.findByRole('list', { name: 'Market resolved Yes by branch' })
  return within(list)
    .getAllByRole('listitem')
    .map((li) => within(li))
}

describe('FR-396: the Outcomes panel shows one row per fan-out branch', () => {
  it('FR396_recording_a_fan_out_metric_once_shows_a_row_per_branch (§4.86 example: 0.16, 0.04, 0.49)', async () => {
    const { project, access } = memberOf('contributor')
    const stored = seedForecastOutcomesRun(project)
    const { user } = await renderPipeline(project.id, access)
    const panel = within(await screen.findByRole('region', { name: 'Outcomes' }))
    const metric = within(await panel.findByRole('listitem', { name: 'Market resolved Yes' }))
    expect(valueOf(metric, 'Outcome')).toBe('Not recorded')

    await user.click(await metric.findByRole('button', { name: 'Record Market resolved Yes' }))
    await user.click(metric.getByRole('radio', { name: 'Yes' }))
    await user.click(metric.getByRole('button', { name: 'Save' }))

    // D-0.9.0-25: the POST answers with the first branch only; the list refetches and shows all three.
    const rows = await branchRows(panel)
    await waitFor(() => {
      expect(rows).toHaveLength(3)
    })
    expect(rows.map((r) => r.getByText(/^Market resolved Yes · /).textContent)).toEqual([
      'Market resolved Yes · Branch alpha',
      'Market resolved Yes · Branch beta',
      'Market resolved Yes · Branch gamma',
    ])
    expect(rows.map((r) => [valueOf(r, 'Prediction'), valueOf(r, 'Brier score'), valueOf(r, 'Outcome')])).toEqual([
      ['0.6', '0.16', 'Yes'],
      ['0.8', '0.04', 'Yes'],
      ['0.3', '0.49', 'Yes'],
    ])
    expect(panel.getByRole('listitem', { name: 'Market resolved Yes · Branch beta' })).toBeInTheDocument()
    // One change control for the metric, not one per branch.
    expect(metric.getAllByRole('button', { name: 'Change Market resolved Yes' })).toHaveLength(1)
    const recorded = pipelinesDb.outcomes.filter((s) => s.pipelineRunId === stored.run.id)
    expect(recorded.map((s) => s.branch)).toEqual(['alpha', 'beta', 'gamma'])
  })

  it('FR396_changing_a_fan_out_metric_supersedes_every_branch_and_records_once', async () => {
    const { project, access } = memberOf('owner')
    const stored = seedForecastOutcomesRun(project)
    for (const [branch, prediction] of [['alpha', 0.6], ['beta', 0.8], ['gamma', 0.3]] as const) {
      seedDeclaredOutcome(stored, { metric: 'hit', kind: 'probability_brier', value: 1, prediction, score: (prediction - 1) ** 2, branch })
    }
    const { user } = await renderPipeline(project.id, access)
    const panel = within(await screen.findByRole('region', { name: 'Outcomes' }))
    const metric = within(await panel.findByRole('listitem', { name: 'Market resolved Yes' }))
    expect(await branchRows(panel)).toHaveLength(3)

    await user.click(metric.getByRole('button', { name: 'Change Market resolved Yes' }))
    await user.click(metric.getByRole('radio', { name: 'No' }))
    await user.click(metric.getByRole('button', { name: 'Save' }))

    await waitFor(async () => {
      expect((await branchRows(panel)).map((r) => valueOf(r, 'Brier score'))).toEqual(['0.36', '0.64', '0.09'])
    })
    const all = pipelinesDb.outcomes.filter((s) => s.pipelineRunId === stored.run.id)
    expect(all.filter((s) => !s.supersededAt).map((s) => [s.branch, s.value])).toEqual([
      ['alpha', 0],
      ['beta', 0],
      ['gamma', 0],
    ])
    expect(all.filter((s) => s.supersededAt)).toHaveLength(3)
  })

  it('FR396_current_branch_scores_ignore_superseded_and_unbranched_scores', () => {
    const base = { pipelineRunId: 'r', target: {}, kind: 'probability_brier' as const, value: 1, prediction: 0.5, score: 0.25, observedAt: 'x', source: 's', createdBy: null, createdAt: 'x', declared: true }
    const scores = [
      { ...base, id: '1', metric: 'hit', branch: 'alpha', supersededAt: 'x' },
      { ...base, id: '2', metric: 'hit', branch: 'alpha', supersededAt: null },
      { ...base, id: '3', metric: 'hit', branch: 'sample-2', supersededAt: null },
      { ...base, id: '4', metric: 'hit', branch: null, supersededAt: null },
      { ...base, id: '5', metric: 'other', branch: 'alpha', supersededAt: null },
    ]
    expect(currentBranchScores(scores, 'hit').map((s) => s.id)).toEqual(['2', '3'])
  })

  it('FR396_numeric_branch_reads_through_branchLabel', async () => {
    const { project, access } = memberOf('viewer')
    const stored = seedForecastOutcomesRun(project)
    seedDeclaredOutcome(stored, { metric: 'hit', kind: 'probability_brier', value: 1, prediction: 0.5, score: 0.25, branch: '0' })
    await renderPipeline(project.id, access)
    const panel = within(await screen.findByRole('region', { name: 'Outcomes' }))
    expect(await panel.findByRole('listitem', { name: 'Market resolved Yes · Branch 1' })).toBeInTheDocument()
  })
})
