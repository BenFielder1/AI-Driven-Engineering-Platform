import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { DOCS_URL } from '../../../lib/site'
import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { renderRoute } from '../../../test/render'
import { officialPacks } from '../content/packs'
import { platformSection, productAreas, type ProductPageContent } from '../content/product'
import { buildPage } from '../content/product-build'
import { enginePage } from '../content/product-engine'
import { packsPage } from '../content/product-packs'
import { developersPage, marketplacePage } from '../content/product-share'

afterEach(() => {
  setTheme('light')
})

async function render(path: string) {
  const result = await renderRoute(path)
  await screen.findByRole('heading', { level: 1 })
  return result
}

const PAGES: readonly (readonly [string, ProductPageContent])[] = [
  ['/product/engine', enginePage],
  ['/product/packs', packsPage],
  ['/product/marketplace', marketplacePage],
  ['/product/developers', developersPage],
  ['/product/build', buildPage],
]

/** The page's Get started CTA: → /register, with the docs beside it (FR-543). */
function expectCta() {
  const cta = within(screen.getByTestId('product-cta'))
  expect(cta.getByRole('link', { name: 'Get started' })).toHaveAttribute('href', '/register')
  expect(cta.getByRole('link', { name: /^Read the docs/ })).toHaveAttribute('href', DOCS_URL)
}

describe('FR-543 /product overview', () => {
  it('FR543_overview: one two-tone h1, a card per area (Tevrin Engine first), the #platform section and the CTA', async () => {
    await render('/product')

    const h1 = screen.getByRole('heading', { level: 1 })
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
    expect(h1).toHaveTextContent('Tevrin Engine and Tevrin Build')
    // FR-555: the muted second line is inside the h1.
    expect(h1.querySelector('[data-part="second"]')).toHaveClass('heading-second')
    const cards = screen.getAllByTestId('product-area')
    expect(cards.map((c) => within(c).getByRole('link').getAttribute('href'))).toEqual(productAreas.map((a) => a.href))
    expect(productAreas[0]?.part).toBe('Tevrin Engine')
    const platform = document.getElementById('platform')
    expect(platform).not.toBeNull()
    expect(within(platform ?? document.body).getByRole('heading', { level: 2 })).toHaveTextContent(platformSection.title)
    expect(within(platform ?? document.body).getByRole('link', { name: /LLM providers guide/ })).toHaveAttribute('href', `${DOCS_URL}guides/llm-providers/`)
    expectCta()
  })
})

describe('FR-543 product pages', () => {
  it.each(PAGES.map(([path, content]) => [path, content]))(
    'FR543_sections: %s has one h1, an anchored section per feature with an h2 and a docs link, and the CTA',
    async (path, content) => {
      await render(path)

      expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
      const sections = screen.getAllByTestId('feature-section')
      expect(sections.map((s) => s.id)).toEqual(content.sections.map((s) => s.id))
      sections.forEach((section, i) => {
        const expected = content.sections[i]
        expect(within(section).getByRole('heading', { level: 2 })).toHaveTextContent(expected?.title ?? '')
        const docs = within(section).getByRole('link', { name: new RegExp(`^${expected?.docs.label ?? ''}`) })
        expect(docs.getAttribute('href')).toMatch(new RegExp(`^${DOCS_URL}`))
        expect(docs).toHaveAttribute('target', '_blank')
      })
      const jump = within(screen.getByRole('navigation', { name: 'On this page' }))
      expect(jump.getAllByRole('link').map((a) => a.getAttribute('href'))).toEqual(content.sections.map((s) => `#${s.id}`))
      expectCta()
    },
  )

  it('FR543_packs: each official pack states its job as an outcome, its agents as roles and where a person decides', async () => {
    await render('/product/packs')

    for (const pack of officialPacks) {
      const section = within(document.getElementById(pack.anchor) ?? document.body)
      expect(section.getByRole('heading', { level: 2 })).toHaveTextContent(pack.outcome)
      expect(section.getByText(`Agents: ${pack.roles.join(', ')}`)).toBeInTheDocument()
      expect(section.getByText(`Where you decide: ${pack.decision}`)).toBeInTheDocument()
      expect(section.getByRole('link', { name: new RegExp(`^${pack.name} guide`) })).toHaveAttribute('href', pack.docsHref)
    }
  })

  it('FR220_FR543_previews: previews are aria-hidden, inert, drawn dark in both themes (§7.3) and captioned; no graph library', async () => {
    setTheme('light')
    await render('/product/engine')
    const previews = screen.getAllByTestId('product-preview')

    expect(previews.length).toBeGreaterThanOrEqual(5)
    for (const preview of previews) {
      const drawing = preview.firstElementChild
      expect(drawing).toHaveAttribute('aria-hidden', 'true')
      expect(drawing).toHaveAttribute('inert')
      expect(drawing).toHaveClass('dark')
      expect(drawing?.querySelectorAll('a, button, input, [tabindex]')).toHaveLength(0)
      expect(within(preview).getByText(/^Preview:/)).toBeInTheDocument()
    }
    expect(document.querySelector('.react-flow')).toBeNull()
  })

  it.each(['/product', ...PAGES.map(([p]) => p)].flatMap((path) => THEMES.map((t) => [path, t] as const)))('FR543_axe: %s has no axe violations (%s)', async (path, theme) => {
    setTheme(theme)
    const { container } = await render(path)

    expect(await axeViolations(container)).toEqual([])
  })
})
