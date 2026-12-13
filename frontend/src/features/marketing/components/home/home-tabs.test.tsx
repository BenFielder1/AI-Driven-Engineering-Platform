import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { HomeTabs } from './home-tabs'

const tabs = [
  { id: 'design', label: 'Design', panel: <p>Design panel</p> },
  { id: 'rules', label: 'Rules', panel: <p>Rules panel</p> },
  { id: 'run', label: 'Run', panel: <p>Run panel <a href="/product/engine#runs">Runs</a></p> },
]

function setup() {
  const user = userEvent.setup()
  render(<HomeTabs tabs={tabs} label="Design, add rules, run" />)
  const tab = (name: string) => screen.getByRole('tab', { name })
  return { user, tab }
}

describe('FR-542 home tabs (D-1.0.0-99, WAI-ARIA tabs pattern)', () => {
  it('FR542_tabs_roles: a labelled tablist, the first tab selected and tabbable, its panel labelled by it, the others hidden', () => {
    const { tab } = setup()

    expect(screen.getByRole('tablist', { name: 'Design, add rules, run' })).toBeInTheDocument()
    expect(tab('Design')).toHaveAttribute('aria-selected', 'true')
    expect(tab('Design')).toHaveAttribute('tabindex', '0')
    expect(tab('Rules')).toHaveAttribute('tabindex', '-1')
    const panel = screen.getByRole('tabpanel')
    expect(panel).toHaveTextContent('Design panel')
    expect(panel).toHaveAccessibleName('Design')
    expect(tab('Design')).toHaveAttribute('aria-controls', panel.id)
    expect(screen.getAllByRole('tabpanel')).toHaveLength(1)
  })

  it('FR542_tabs_keyboard: ArrowRight and ArrowLeft move and select (wrapping), Home and End jump, with roving tabindex', async () => {
    const { user, tab } = setup()

    await user.tab()
    expect(tab('Design')).toHaveFocus()
    await user.keyboard('{ArrowRight}')
    expect(tab('Rules')).toHaveFocus()
    expect(tab('Rules')).toHaveAttribute('aria-selected', 'true')
    expect(tab('Rules')).toHaveAttribute('tabindex', '0')
    expect(tab('Design')).toHaveAttribute('tabindex', '-1')
    expect(screen.getByRole('tabpanel')).toHaveTextContent('Rules panel')

    await user.keyboard('{End}')
    expect(tab('Run')).toHaveFocus()
    await user.keyboard('{ArrowRight}')
    expect(tab('Design')).toHaveFocus()
    await user.keyboard('{ArrowLeft}')
    expect(tab('Run')).toHaveFocus()
    await user.keyboard('{Home}')
    expect(tab('Design')).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('tabpanel')).toHaveTextContent('Design panel')
  })

  it('FR542_tabs_click_and_tab_out: a click selects a tab, and Tab leaves the tablist for the panel's first link (the panel itself isn't a tab stop, as it holds focusable content)', async () => {
    const { user, tab } = setup()

    await user.click(tab('Run'))
    expect(screen.getByRole('tabpanel')).toHaveTextContent('Run panel')
    await user.tab()
    expect(screen.getByRole('link', { name: 'Runs' })).toHaveFocus()
  })
})
