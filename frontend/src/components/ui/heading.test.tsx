import { render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { Heading } from './heading'

afterEach(() => {
  document.documentElement.className = ''
})

describe('FR-555: Heading', () => {
  it('FR555_two_tone: one heading element with a muted second line; the name is the whole sentence', () => {
    render(
      <Heading level={1} second="Agents do the work. You decide at the gates." className="text-4xl">
        AI workflows you can watch, approve and ship.
      </Heading>,
    )
    const h1 = screen.getByRole('heading', { level: 1 })
    expect(h1).toHaveAccessibleName('AI workflows you can watch, approve and ship. Agents do the work. You decide at the gates.')
    const second = h1.querySelector('[data-part="second"]')
    expect(second).toHaveClass('heading-second')
    expect(second).toHaveTextContent('Agents do the work. You decide at the gates.')
  })

  it('FR555_single: without a second line it is a plain heading at the given level (h2 by default)', () => {
    render(<Heading>Runs</Heading>)
    const h2 = screen.getByRole('heading', { level: 2, name: 'Runs' })
    expect(h2.querySelector('[data-part="second"]')).toBeNull()
  })

  for (const theme of THEMES) {
    it(`FR555_axe_${theme}: a two-tone heading passes axe`, async () => {
      setTheme(theme)
      const { container } = render(
        <Heading level={2} second="Every run stops at your gates.">
          Gates
        </Heading>,
      )
      expect(await axeViolations(container)).toEqual([])
    })
  }
})
