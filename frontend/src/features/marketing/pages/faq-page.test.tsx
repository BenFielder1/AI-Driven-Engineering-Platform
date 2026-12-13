import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'

import { DOCS_URL } from '../../../lib/site'
import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { renderRoute } from '../../../test/render'
import { faqs } from '../content/faq'

/** The `i`th element, or a failing test. */
function nth(list: readonly HTMLElement[], i: number): HTMLElement {
  const el = list[i]
  if (!el) {
    throw new Error(`no element ${String(i)}`)
  }
  return el
}

afterEach(() => {
  setTheme('light')
})

async function renderPage() {
  const result = await renderRoute('/faq')
  await screen.findByRole('heading', { level: 1, name: 'Frequently asked questions' })
  return result
}

/** FR-218's questions as 1.0.0 amends them (FR-545 drops "How do I self-host it?"; FR-547 adds six). */
const REQUIRED = [
  'What is Tevrin?',
  'What’s the difference between Tevrin Engine and Tevrin Build?',
  'Is it free?',
  'Can my own app run a workflow?',
  'How do approval gates work?',
  'Can I keep a workflow private?',
  'Do I need a repository?',
  'Which LLM providers work?',
  'Who pays for an app’s LLM calls?',
  'Can I undo what an agent did?',
  'Is there an API?',
  'Was it called AIDE?',
]

describe('FR-218 FAQ', () => {
  it('FR218_FR547_questions: the spec’s questions, each a button in a heading, and no self-hosting question (FR-545)', async () => {
    await renderPage()

    const questions = screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)
    for (const q of REQUIRED) {
      expect(questions).toContain(q)
    }
    expect(questions.filter((q) => /self-host/i.test(q))).toEqual([])
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
  })

  it('FR218_accordion: button with aria-expanded and aria-controls; the region is hidden until opened', async () => {
    const user = userEvent.setup()
    await renderPage()
    const button = screen.getByRole('button', { name: 'Is it free?' })
    const panel = document.getElementById(button.getAttribute('aria-controls') ?? '')

    expect(button).toHaveAttribute('aria-expanded', 'false')
    expect(panel).not.toBeVisible()

    await user.click(button)

    expect(button).toHaveAttribute('aria-expanded', 'true')
    const region = screen.getByRole('region', { name: 'Is it free?' })
    expect(region).toBe(panel)
    // FR-545, FR-562: free while in preview, no billing, links only to /pricing and the docs.
    expect(region).toHaveTextContent('Yes. Tevrin is free to use while it’s in preview. There’s no billing.')
    expect(within(region).getAllByRole('link').map((a) => a.getAttribute('href'))).toEqual(['/pricing', DOCS_URL])
  })

  it('FR218_keyboard: on a focused question, Enter and Space toggle it, arrows, Home and End move between questions', async () => {
    const user = userEvent.setup()
    await renderPage()
    const buttons = within(screen.getByTestId('faq-accordion')).getAllByRole('button')
    const first = nth(buttons, 0)
    const second = nth(buttons, 1)
    const last = nth(buttons, buttons.length - 1)

    first.focus()
    await user.keyboard('{Enter}')
    expect(first).toHaveAttribute('aria-expanded', 'true')
    await user.keyboard(' ')
    expect(first).toHaveAttribute('aria-expanded', 'false')

    await user.keyboard('{ArrowDown}')
    expect(second).toHaveFocus()
    await user.keyboard('{End}')
    expect(last).toHaveFocus()
    await user.keyboard('{ArrowDown}')
    expect(first).toHaveFocus()
    await user.keyboard('{ArrowUp}')
    expect(last).toHaveFocus()
    await user.keyboard('{Home}')
    expect(first).toHaveFocus()
  })

  it('FR218_FR545_still_have_questions: links to the docs only (Q16)', async () => {
    await renderPage()
    const more = within(screen.getByTestId('faq-more'))

    expect(more.getByRole('heading', { name: 'Still have questions?' })).toBeInTheDocument()
    expect(more.getAllByRole('link').map((a) => a.getAttribute('href'))).toEqual([DOCS_URL])
  })

  it('FR218_FR545_wording: no answer says "open source" or links to the repository', () => {
    const all = faqs.map((f) => [f.question, ...f.answer].join(' ')).join(' ')

    expect(all).not.toMatch(/open[\s-]?source/i)
    expect(faqs.flatMap((f) => f.links ?? []).filter((l) => l.href.includes('github.com'))).toEqual([])
  })

  it.each(THEMES.map((t) => [t]))('FR218_axe: /faq has no axe violations, closed and open (%s)', async (theme) => {
    setTheme(theme)
    const user = userEvent.setup()
    const { container } = await renderPage()

    expect(await axeViolations(container)).toEqual([])
    await user.click(screen.getByRole('button', { name: 'What is Tevrin?' }))
    expect(await axeViolations(container)).toEqual([])
  })
})
