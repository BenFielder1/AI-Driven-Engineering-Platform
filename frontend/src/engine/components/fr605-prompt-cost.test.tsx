import { screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'

import { seedCoachRun } from '../../mocks/handlers/pipeline-seeds'
import { seedPromptStats } from '../../mocks/handlers/pipeline-store'
import { THEMES, axeViolations, setTheme } from '../../test/axe'
import { installRunControlMocks, memberOf, renderPipeline } from '../run-control/pipeline-harness.test-utils'
import { promptCostText } from './prompt-comparison'

const row = (promptVersion: string, runs: number, avgCost: number, costUnknownRuns: number) => ({
  agentKey: 'performance-analyst',
  promptVersion,
  runs,
  avgInputTokens: 1000,
  avgOutputTokens: 300,
  avgCost,
  avgLatencyMs: 800,
  avgDurationMs: 9000,
  failureRate: 0,
  outcomes: [],
  costUnknownRuns,
})

beforeEach(() => {
  installRunControlMocks()
})
afterEach(() => {
  setTheme('light')
})

describe('FR-605: prompt comparison cost', { timeout: 40_000 }, () => {
  it('FR605_prompt_cost_text: the average names the priced runs, and no priced run reads "Cost unknown" (FR-602)', () => {
    expect(promptCostText(row('1', 4, 0.02, 0))).toEqual({ value: '$0.02', note: null })
    expect(promptCostText(row('1', 4, 0.02, 1))).toEqual({ value: '$0.02', note: 'Average of 3 runs; 1 with unknown cost' })
    expect(promptCostText(row('1', 2, 0, 2))).toEqual({ value: 'Cost unknown', note: null })
  })

  it.each(THEMES)('FR605_prompt_cost_table: the table shows the note and "Cost unknown" without axe violations (%s theme)', async (theme) => {
    setTheme(theme)
    const { project, access } = memberOf('viewer')
    seedCoachRun(project)
    seedPromptStats(project, 'impulse-coach', [row('1', 4, 0.02, 1), row('2', 2, 0, 2)])
    await renderPipeline(project.id, access)
    const region = await screen.findByRole('region', { name: 'Prompt versions' })
    const table = await within(region).findByRole('table', { name: 'performance-analyst' })
    const [v1, v2] = within(table).getAllByRole('row').slice(1)
    expect(v1).toHaveTextContent('Average of 3 runs; 1 with unknown cost')
    expect(v2).toHaveTextContent('Cost unknown')
    expect(v2).not.toHaveTextContent('$0.00')
    expect(await axeViolations(table)).toEqual([])
  })
})
