import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { brandIcons } from '../../components/brand-icons'
import { signInAs } from '../../mocks/handlers/auth'
import { renderRoute } from '../../test/render'

const markPath = (element: Element) => element.querySelector('svg[aria-hidden="true"] path')?.getAttribute('d')

describe('FR-593: the Connections page', () => {
  it('FR593_five_cards: LLM providers, Source control, Deployment platforms, Databases and Issue trackers, each one card', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/settings/connections')
    await screen.findByRole('heading', { level: 1, name: 'Connections' })

    const cards = ['LLM providers', 'Source control', 'Deployment platforms', 'Databases', 'Issue trackers']
    expect(screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual(cards)
    for (const name of cards) {
      const card = screen.getByRole('region', { name })
      // The same card surface for every section (panelClass: rounded-xl, hairline border, no shadow).
      expect(card.className, name).toContain('rounded-xl')
      expect(card.className, name).toContain('border')
      expect(card.className, name).not.toMatch(/shadow/)
    }
  })

  it('FR593_source_control_one_card: Source control is one card with three rows, each with its icon', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/settings/connections')
    await screen.findByRole('heading', { level: 1, name: 'Connections' })

    const source = screen.getByRole('region', { name: 'Source control' })
    const rows = within(source).getByTestId('source-control-rows')
    const providers = [...rows.children]
    expect(providers.map((row) => row.querySelector('h3')?.textContent)).toEqual(['GitHub', 'GitLab', 'Bitbucket'])
    for (const [row, slug] of providers.map((row, i) => [row, (['github', 'gitlab', 'bitbucket'] as const)[i]] as const)) {
      // A row, not a card of its own.
      expect(row.className).not.toContain('rounded-xl')
      expect(markPath(row.querySelector('h3') as Element)).toBe(brandIcons[slug ?? 'github'])
    }
  })
})
