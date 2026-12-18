import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { fixtureReviewDefinition } from '../../mocks/handlers/pipeline-definitions'
import { seedFixtureRun, seedUnknownCostRun } from '../../mocks/handlers/pipeline-seeds'
import { mockUsage, workedExampleUsage } from '../../mocks/handlers/usage'
import { THEMES, axeViolations, setTheme } from '../../test/axe'
import { renderRoute } from '../../test/render'
import type { TimelineItem } from '../api/types'
import { ROUTE_TESTS, runsPath, seedEngineProject, waitForRuns } from '../engine-routes.test-utils'
import { definitionLabels } from '../labels'
import { describeEntry } from '../timeline-text'

const labels = definitionLabels(fixtureReviewDefinition)
const agentRunItem = (extra: Partial<TimelineItem>): TimelineItem =>
  ({ id: 'x', at: '2026-11-01T10:00:00Z', kind: 'agent_run', stageId: 'draft', agentKey: 'drafter', agentRunStatus: 'succeeded', model: 'm', inputTokens: 520_000, outputTokens: 5_000, ...extra })

afterEach(() => {
  setTheme('light')
})

describe('FR-605: timeline agent_run entries', () => {
  it('FR605_timeline_split: an agent run lists every input token, the cache split, the cached share and the cost', () => {
    const { facts } = describeEntry(agentRunItem({ cost: 0.38, usage: workedExampleUsage }), labels)
    expect(facts).toContain('520,000 in / 5,000 out tokens')
    expect(facts).toContain('400,000 cached · 100,000 written')
    expect(facts).toContain('76.9% of input from cache')
    expect(facts).toContain('$0.38')
  })

  it('FR605_timeline_cost_unknown: an unpriced model reads "Cost unknown", never $0.00 (FR-602)', () => {
    const { facts } = describeEntry(agentRunItem({ cost: null, usage: mockUsage(520_000, 5_000, null) }), labels)
    expect(facts).toContain('Cost unknown')
    expect(facts.some((f) => f.includes('$0.00'))).toBe(false)
  })

  it('FR605_timeline_before_usage: an entry without usage keeps its recorded cost', () => {
    expect(describeEntry(agentRunItem({ cost: 0.05, usage: null }), labels).facts).toContain('$0.05')
  })
})

describe('FR-605: the run header totals', ROUTE_TESTS, () => {
  it('FR605_header_note: with a run of unknown cost, the cost reads "≥ $x" and names the unknown runs; tokens count every token', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedUnknownCostRun(project)
    await renderRoute(runsPath(project.id))
    await waitForRuns()
    const summary = await screen.findByTestId('run-summary')
    expect(within(summary).getByTestId('run-cost')).toHaveTextContent('≥ $0.38')
    expect(within(summary).getByTestId('run-cost-note')).toHaveTextContent('Includes 1 run with unknown cost')
    // Budgets count every token, as today: 520,000 + 1,200 in, 5,000 + 800 out.
    expect(summary).toHaveTextContent('527,000')
    expect(within(summary).getByTestId('run-cache-split')).toHaveTextContent('400,720 cached · 100,120 written · 76.9% of input from cache')
  })

  it('FR605_header_known: with every run priced, the cost has no note', async () => {
    signInAs()
    const project = seedEngineProject('fixture')
    seedFixtureRun(project)
    await renderRoute(runsPath(project.id))
    await waitForRuns()
    const summary = await screen.findByTestId('run-summary')
    expect(within(summary).getByTestId('run-cost')).toHaveTextContent('$0.15')
    expect(within(summary).queryByTestId('run-cost-note')).not.toBeInTheDocument()
  })

  it.each(THEMES)('FR605_axe_header: the header with an unknown cost has no axe violations (%s theme)', async (theme) => {
    setTheme(theme)
    signInAs()
    const project = seedEngineProject('fixture')
    seedUnknownCostRun(project)
    await renderRoute(runsPath(project.id))
    await waitForRuns()
    expect(await axeViolations(await screen.findByTestId('run-summary'))).toEqual([])
  })
})
