import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { seedAdminRun } from '../../mocks/handlers/admin'
import { signInAs } from '../../mocks/handlers/auth'
import { seedProject } from '../../mocks/handlers/projects'
import { mockUsage, workedExampleUsage } from '../../mocks/handlers/usage'
import { THEMES, axeViolations, setTheme } from '../../test/axe'
import { renderRoute } from '../../test/render'

async function openAdminRuns() {
  signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'admin' })
  const p = seedProject({ name: 'Inventory tracker' })
  seedAdminRun({ projectId: p.id, projectName: p.name, agent: 'idea_refinement', model: 'claude-sonnet-5-5', inputTokens: 520_000, outputTokens: 5_000, costEstimate: 0.38, usage: workedExampleUsage })
  // FR-602: costEstimate is 0 for a model with no price; the page must not show it as $0.00.
  seedAdminRun({ projectId: p.id, projectName: p.name, agent: 'spec_generator', model: 'unpriced-model-1', inputTokens: 1_200, outputTokens: 800, costEstimate: 0, usage: mockUsage(1_200, 800, null) })
  // Ollama and Fake runs cost $0, not unknown.
  seedAdminRun({ projectId: p.id, projectName: p.name, agent: 'plan_generator', provider: 'fake', model: 'fake-1', inputTokens: 100, outputTokens: 50, costEstimate: 0 })
  const utils = await renderRoute('/admin/runs')
  await screen.findByRole('heading', { level: 2, name: 'Agent runs' })
  await waitFor(() => {
    expect(screen.queryByText('Loading runs…')).not.toBeInTheDocument()
  })
  return utils
}

function rowFor(label: string): HTMLElement {
  const row = within(screen.getByRole('table', { name: /Agent runs of every project/ }))
    .getAllByRole('row')
    .find((r) => within(r).queryByRole('button', { name: new RegExp(`^${label} run`) }))
  if (!row) {
    throw new Error(`No row for ${label}`)
  }
  return row
}

afterEach(() => {
  setTheme('light')
})

describe('FR-605: the admin run log', () => {
  it('FR605_admin_split: a row shows every input token / output with the cached share and the cost', async () => {
    await openAdminRuns()
    const row = rowFor('Idea refinement')
    expect(row).toHaveTextContent('520,000 / 5,000')
    expect(within(row).getByText('76.9% of input from cache')).toBeInTheDocument()
    expect(row).toHaveTextContent('$0.38')
  })

  it('FR605_admin_cost_unknown: an unpriced model reads "Cost unknown"; a Fake run costs $0.00 (FR-602)', async () => {
    await openAdminRuns()
    expect(rowFor('Spec generator')).toHaveTextContent('Cost unknown')
    expect(rowFor('Spec generator')).not.toHaveTextContent('$0.00')
    expect(rowFor('Plan generator')).toHaveTextContent('$0.00')
  })

  it.each(THEMES)('FR605_axe_admin: the run log has no axe violations (%s theme)', async (theme) => {
    setTheme(theme)
    const { container } = await openAdminRuns()
    expect(await axeViolations(container)).toEqual([])
  })
})
