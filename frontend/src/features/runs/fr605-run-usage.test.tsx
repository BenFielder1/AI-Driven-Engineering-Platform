import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { seedProject, type StoredProject } from '../../mocks/handlers/projects'
import { seedRun } from '../../mocks/handlers/runs'
import { mockUsage, workedExampleUsage } from '../../mocks/handlers/usage'
import { THEMES, axeViolations, setTheme } from '../../test/axe'
import { renderRoute } from '../../test/render'

function seedProjectWithRuns(): StoredProject {
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const project = seedProject({ currentPhase: 'specification', members: [{ userId: me.id, role: 'owner' }] })
  seedRun(project, {
    agent: 'idea_refinement',
    model: 'claude-sonnet-5-5',
    inputTokens: 520_000,
    outputTokens: 5_000,
    costEstimate: 0.38,
    usage: workedExampleUsage,
  })
  // FR-602: a model with no price: costEstimate stays 0, usage.cost is null.
  seedRun(project, { agent: 'spec_generator', model: 'unpriced-model-1', inputTokens: 1_200, outputTokens: 800, costEstimate: 0, usage: mockUsage(1_200, 800, null) })
  return project
}

async function openRuns(project: StoredProject, query = '') {
  const utils = await renderRoute(`/build/${project.id}/runs${query}`)
  await screen.findByRole('heading', { name: 'Agent runs', hidden: true })
  await waitFor(() => {
    expect(screen.queryByText('Loading runs…')).not.toBeInTheDocument()
  })
  return { ...utils, user: userEvent.setup() }
}

function rowFor(label: string): HTMLElement {
  const table = screen.getByRole('table', { name: /Agent runs, newest first/ })
  const row = within(table)
    .getAllByRole('row')
    .find((r) => within(r).queryByRole('button', { name: new RegExp(`^${label} run`) }))
  if (!row) {
    throw new Error(`No row for ${label}`)
  }
  return row
}

const wideMatchMedia = globalThis.matchMedia
beforeEach(() => {
  globalThis.matchMedia = (query: string) => {
    const list = wideMatchMedia(query)
    Object.defineProperty(list, 'matches', { value: query.includes('48rem') })
    return list
  }
})
afterEach(() => {
  globalThis.matchMedia = wideMatchMedia
  setTheme('light')
})

describe('FR-605: the Agent runs page', () => {
  it('FR605_list_cached_share: a row shows every input token / output with the cached share, and the cost', async () => {
    await openRuns(seedProjectWithRuns())
    const row = rowFor('Idea refinement')
    expect(row).toHaveTextContent('520,000 / 5,000')
    expect(within(row).getByText('76.9% of input from cache')).toBeInTheDocument()
    expect(row).toHaveTextContent('$0.38')
  })

  it('FR605_list_cost_unknown: a run on an unpriced model reads "Cost unknown", not $0.00 (FR-602)', async () => {
    await openRuns(seedProjectWithRuns())
    const row = rowFor('Spec generator')
    expect(row).toHaveTextContent('Cost unknown')
    expect(row).not.toHaveTextContent('$0.00')
  })

  it('FR605_detail_split: the run detail splits the input and counts every token in the total', async () => {
    const project = seedProjectWithRuns()
    const run = project.runs.find((r) => r.agent === 'idea_refinement')
    await openRuns(project, `?run=${run?.id ?? ''}`)
    const dialog = await screen.findByRole('dialog')
    await within(dialog).findByText('Read from cache')
    const value = (term: string) => within(dialog).getByText(term, { selector: 'dt' }).nextElementSibling?.textContent
    expect(value('Input tokens')).toBe('520,000')
    expect(value('Uncached input')).toBe('20,000')
    expect(value('Read from cache')).toBe('400,000')
    expect(value('Written to cache')).toBe('100,000')
    expect(value('Cached share')).toBe('76.9%')
    expect(value('Total tokens')).toBe('525,000')
    expect(value('Cost')).toBe('$0.38')
  })

  it.each(THEMES)('FR605_axe_runs: the list with a run of unknown cost has no axe violations (%s theme)', async (theme) => {
    setTheme(theme)
    const { container } = await openRuns(seedProjectWithRuns())
    expect(await axeViolations(container)).toEqual([])
  })
})
