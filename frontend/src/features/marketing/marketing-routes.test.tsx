import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { delay, http } from 'msw'
import type { Metadata } from 'next'
import { afterEach, describe, expect, it } from 'vitest'

import { marketingPaths } from '../../lib/app-paths'
import { DOCS_URL } from '../../lib/site'
import { signInAs } from '../../mocks/handlers/auth'
import { server } from '../../mocks/server'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { fullPageNavigations } from '../../test/full-page'
import { currentHref, renderRoute } from '../../test/render'
import { marketingPages, TAGLINE } from './content/pages'
import { headerGroups } from './content/site-nav'

afterEach(() => {
  setTheme('light')
})

async function renderMarketing(path: string) {
  const result = await renderRoute(path)
  await screen.findByRole('heading', { level: 1 })
  return result
}

function header() {
  return screen.getByTestId('marketing-header')
}

describe('FR-210 marketing shell', () => {
  it.each(marketingPaths.map((p) => [p]))('FR210_single_h1: %s renders the shell and exactly one h1', async (path) => {
    await renderMarketing(path)

    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
    expect(screen.getByRole('link', { name: 'Skip to content' })).toHaveAttribute('href', '#main')
    expect(screen.getByRole('main')).toHaveAttribute('id', 'main')
    expect(screen.getByTestId('marketing-footer')).toBeInTheDocument()
  })

  it('FR210_FR546_FR585_header_groups: small-mark logo, Product, Developers and Resources disclosures, Pricing, then Sign in and Get started', async () => {
    await renderMarketing('/product/engine')
    const bar = within(header())

    const logo = bar.getByRole('link', { name: 'Tevrin home' })
    expect(logo).toHaveAttribute('href', '/')
    // FR-552: the header draws the small mark (24 px).
    expect(logo.querySelector('[data-slot="brand-mark"]')).toHaveAttribute('data-variant', 'small')
    const navElement = bar.getByRole('navigation', { name: 'Primary' })
    const nav = within(navElement)
    // FR-585: the disclosure pattern, not a menu.
    expect(nav.getAllByRole('button').map((b) => b.textContent)).toEqual(['Product', 'Developers', 'Resources'])
    for (const button of nav.getAllByRole('button')) {
      expect(button).toHaveAttribute('aria-expanded', 'false')
      expect(button).toHaveClass('label')
    }
    expect(navElement.querySelector('[role="menu"], [role="menuitem"]')).toBeNull()
    // Closed panels show no links; Pricing is a plain link.
    expect(nav.getAllByRole('link').map((a) => [a.textContent, a.getAttribute('href')])).toEqual([['Pricing', '/pricing']])
    expect(nav.getByRole('link', { name: 'Pricing' })).toHaveClass('label')
    // The group holding the current page is drawn as current.
    expect(nav.getByRole('button', { name: 'Product' })).toHaveAttribute('data-current', 'true')
    // FR-545: no repository link.
    expect(bar.queryByRole('link', { name: /GitHub/ })).not.toBeInTheDocument()
    expect(bar.getByRole('link', { name: 'Sign in' })).toHaveAttribute('href', '/login')
    expect(bar.getByRole('link', { name: 'Get started' })).toHaveAttribute('href', '/register')
    expect(bar.queryByRole('link', { name: 'Open app' })).not.toBeInTheDocument()
  })

  it('FR585_panels: each panel lists its pages with a one-line description; internal links are marketing routes', async () => {
    await renderMarketing('/product/engine')
    const user = userEvent.setup()
    const nav = within(within(header()).getByRole('navigation', { name: 'Primary' }))
    const panelLinks = async (group: string) => {
      const button = nav.getByRole('button', { name: group })
      await user.click(button)
      expect(button).toHaveAttribute('aria-expanded', 'true')
      const panel = document.getElementById(button.getAttribute('aria-controls') ?? '')
      if (panel === null) {
        throw new Error(`no panel for ${group}`)
      }
      expect(panel).toBeVisible()
      const links = within(panel).getAllByRole('link')
      for (const link of links) {
        expect(link, link.textContent).toHaveAccessibleDescription(/\w.+\./)
      }
      return links.map((a) => [a.textContent.replace(' ↗ (opens in a new tab)', ' ↗'), a.getAttribute('href')])
    }

    expect(await panelLinks('Product')).toEqual([
      ['Engine', '/product/engine'],
      ['Build', '/product/build'],
      ['Packs', '/product/packs'],
      ['Marketplace', '/product/marketplace'],
    ])
    expect(nav.getByRole('link', { name: 'Engine' })).toHaveAttribute('aria-current', 'page')
    // Opening another group closes the first: one panel at a time.
    expect(await panelLinks('Developers')).toEqual([
      ['Developer apps', '/product/developers'],
      ['Integrate a workflow ↗', `${DOCS_URL}guides/integrate-a-workflow/`],
      ['Consumer API reference ↗', `${DOCS_URL}reference/consumer-api/`],
      ['OAuth reference ↗', `${DOCS_URL}reference/oauth/`],
    ])
    expect(nav.getByRole('button', { name: 'Product' })).toHaveAttribute('aria-expanded', 'false')
    expect(await panelLinks('Resources')).toEqual([
      ['How it works', '/how-it-works'],
      ['Integrations', '/integrations'],
      ['Security', '/security'],
      ['FAQ', '/faq'],
      ['Changelog', '/changelog'],
      ['Docs ↗', DOCS_URL],
    ])
    const docs = nav.getByRole('link', { name: /^Docs/ })
    expect(docs).toHaveAttribute('target', '_blank')
    expect(docs).toHaveAttribute('rel', 'noopener noreferrer')
    const internal = headerGroups.flatMap((g) => g.items).filter((i) => i.external !== true)
    expect(internal.filter((i) => !(marketingPaths as readonly string[]).includes(i.href))).toEqual([])
  })

  it('FR585_keyboard: Enter opens Product, Escape closes it and returns focus to its button', async () => {
    await renderMarketing('/')
    const user = userEvent.setup()
    const nav = within(within(header()).getByRole('navigation', { name: 'Primary' }))
    const product = nav.getByRole('button', { name: 'Product' })

    product.focus()
    await user.keyboard('{Enter}')

    expect(product).toHaveAttribute('aria-expanded', 'true')
    const engine = nav.getByRole('link', { name: 'Engine' })
    await user.tab()
    expect(engine).toHaveFocus()

    await user.keyboard('{Escape}')

    expect(product).toHaveAttribute('aria-expanded', 'false')
    expect(product).toHaveFocus()
    expect(nav.queryByRole('link', { name: 'Engine' })).not.toBeInTheDocument()
  })

  it('FR585_close_outside: a click outside, or choosing a link, closes the open panel', async () => {
    const { router } = await renderMarketing('/')
    const user = userEvent.setup()
    const nav = within(within(header()).getByRole('navigation', { name: 'Primary' }))
    const resources = nav.getByRole('button', { name: 'Resources' })

    await user.click(resources)
    await user.click(screen.getByRole('heading', { level: 1 }))
    expect(resources).toHaveAttribute('aria-expanded', 'false')

    await user.click(resources)
    await user.click(nav.getByRole('link', { name: 'FAQ' }))

    expect(await screen.findByRole('heading', { level: 1, name: /question/i })).toBeInTheDocument()
    expect(currentHref(router)).toBe('/faq')
    expect(resources).toHaveAttribute('aria-expanded', 'false')
  })

  it('FR210_signed_in: the header swaps Sign in and Get started for Open app (→ /home) once me resolves', async () => {
    signInAs({ name: 'Ada' })
    await renderMarketing('/product')

    expect(await within(header()).findByRole('link', { name: 'Open app' })).toHaveAttribute('href', '/home')
    expect(within(header()).queryByRole('link', { name: 'Sign in' })).not.toBeInTheDocument()
    expect(within(header()).queryByRole('link', { name: 'Get started' })).not.toBeInTheDocument()
  })

  it('FR210_get_started: Get started opens /register', async () => {
    const { router } = await renderMarketing('/faq')

    await userEvent.setup().click(within(header()).getByRole('link', { name: 'Get started' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Create your Tevrin account' })).toBeInTheDocument()
    expect(currentHref(router)).toBe('/register')
    // FR-538: /register goes on to the auth host's Create an account page.
    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Fhome&prompt=create'])
    })
  })

  it('FR210_FR585_mobile_menu: the menu button opens a sheet with the same groups as accordions; Escape closes it and focus returns', async () => {
    await renderMarketing('/')
    const user = userEvent.setup()
    const button = within(header()).getByRole('button', { name: 'Open menu' })

    await user.click(button)

    const sheet = await screen.findByRole('dialog', { name: 'Menu' })
    const menu = within(within(sheet).getByRole('navigation', { name: 'Menu' }))
    expect(menu.getAllByRole('button').map((b) => [b.textContent, b.getAttribute('aria-expanded')])).toEqual([
      ['Product', 'false'],
      ['Developers', 'false'],
      ['Resources', 'false'],
    ])
    expect(menu.getAllByRole('link').map((a) => a.textContent)).toEqual(['Pricing'])
    // Sign in and Get started sit outside the scrolling list, so they're always visible.
    expect(within(sheet).getByRole('link', { name: 'Sign in' })).toBeVisible()
    expect(within(sheet).getByRole('link', { name: 'Get started' })).toBeVisible()

    await user.click(menu.getByRole('button', { name: 'Resources' }))

    expect(menu.getByRole('button', { name: 'Resources' })).toHaveAttribute('aria-expanded', 'true')
    expect(menu.getAllByRole('link').map((a) => a.textContent.replace(' ↗ (opens in a new tab)', ''))).toEqual([
      'How it works',
      'Integrations',
      'Security',
      'FAQ',
      'Changelog',
      'Docs',
      'Pricing',
    ])

    await user.keyboard('{Escape}')

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Menu' })).not.toBeInTheDocument()
    })
    expect(button).toHaveFocus()
  })

  it('FR585_mobile_current_group_open: the group holding the current page starts open', async () => {
    await renderMarketing('/product/packs')
    await userEvent.setup().click(within(header()).getByRole('button', { name: 'Open menu' }))

    const menu = within(within(await screen.findByRole('dialog', { name: 'Menu' })).getByRole('navigation', { name: 'Menu' }))
    expect(menu.getByRole('button', { name: 'Product' })).toHaveAttribute('aria-expanded', 'true')
    expect(menu.getByRole('link', { name: 'Packs' })).toHaveAttribute('aria-current', 'page')
  })

  it('FR210_mobile_menu_navigates: choosing a link in the sheet navigates and closes it', async () => {
    const { router } = await renderMarketing('/')
    const user = userEvent.setup()
    await user.click(within(header()).getByRole('button', { name: 'Open menu' }))

    await user.click(within(await screen.findByRole('dialog', { name: 'Menu' })).getByRole('link', { name: 'Pricing' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Free while in preview' })).toBeInTheDocument()
    expect(currentHref(router)).toBe('/pricing')
    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Menu' })).not.toBeInTheDocument()
    })
  })

  it('FR210_FR546_footer / FR-204: the four columns link to the pages and docs; the bottom row has © year Tevrin and the theme selector', async () => {
    await renderMarketing('/security')
    const footer = within(screen.getByTestId('marketing-footer'))
    const nav = within(footer.getByRole('navigation', { name: 'Footer' }))
    const column = (title: string) => {
      const heading = nav.getByRole('heading', { level: 2, name: title })
      return within(heading.parentElement ?? heading).getAllByRole('link').map((a) => [a.textContent.replace(' ↗ (opens in a new tab)', ' ↗'), a.getAttribute('href')])
    }

    expect(footer.getByText(TAGLINE)).toBeInTheDocument()
    expect(nav.getAllByRole('heading', { level: 2 }).map((h) => h.textContent)).toEqual(['Tevrin Engine', 'Share and integrate', 'Tevrin Build', 'Resources'])
    for (const h of nav.getAllByRole('heading', { level: 2 })) {
      expect(h).toHaveClass('label')
    }
    expect(column('Tevrin Engine')).toEqual([
      ['Overview', '/product/engine'],
      ['Workflow builder', '/product/engine#builder'],
      ['Rules', '/product/engine#rules'],
      ['Runs', '/product/engine#runs'],
      ['Official packs', '/product/packs'],
      ['Sample run', '/demo'],
    ])
    expect(column('Share and integrate')).toEqual([
      ['Marketplace', '/product/marketplace'],
      ['Developer apps', '/product/developers'],
      ['Consumer API reference ↗', `${DOCS_URL}reference/consumer-api/`],
      ['OAuth reference ↗', `${DOCS_URL}reference/oauth/`],
    ])
    expect(column('Tevrin Build')).toEqual([
      ['Overview', '/product/build'],
      ['How it works', '/how-it-works#build'],
      ['Integrations', '/integrations'],
    ])
    expect(column('Resources')).toEqual([
      ['Docs ↗', DOCS_URL],
      ['How it works', '/how-it-works'],
      ['Changelog', '/changelog'],
      ['Pricing', '/pricing'],
      ['Security', '/security'],
      ['FAQ', '/faq'],
    ])
    expect(footer.getByText(/^©/)).toHaveTextContent(`© ${String(new Date().getFullYear())} Tevrin`)
    expect(footer.getByRole('group', { name: 'Theme' })).toBeInTheDocument()
  })

  it.each(THEMES.map((t) => [t]))('FR210_axe: the shell and a marketing page have no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderMarketing('/product')

    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-211 root routing', () => {
  it('FR211_visitor_root: / renders the marketing Home for a visitor', async () => {
    const { router } = await renderMarketing('/')

    // FR-546: the tagline is the §7.1 headline (the M112 home-page step adds its two-tone second line).
    expect(screen.getByRole('heading', { level: 1, name: new RegExp(`^${TAGLINE}`) })).toBeInTheDocument()
    expect(within(screen.getByTestId('home-hero')).getByRole('link', { name: 'Get started' })).toHaveAttribute('href', '/register')
    expect(currentHref(router)).toBe('/')
  })

  it('FR211_never_blocks: marketing content renders while the session check is still pending', async () => {
    server.use(http.get('*/api/auth/me', () => delay('infinite')))
    await renderRoute('/how-it-works')

    expect(await screen.findByRole('heading', { level: 1, name: /^How Tevrin works/ })).toBeInTheDocument()
    expect(within(header()).getByRole('link', { name: 'Sign in' })).toBeInTheDocument()
  })

  it('FR211_signed_in_root: a signed-in user on / is redirected to /home', async () => {
    signInAs({ name: 'Ada' })
    const { router } = await renderRoute('/')

    expect(await screen.findByRole('heading', { level: 1, name: 'Welcome, Ada' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/home')
  })

  it('FR211_other_routes_signed_in: /product stays put for a signed-in user', async () => {
    signInAs({ name: 'Ada' })
    const { router } = await renderMarketing('/product')

    await within(header()).findByRole('link', { name: 'Open app' })
    expect(currentHref(router)).toBe('/product')
  })
})

describe('Marketing 404 (SPEC §7)', () => {
  it('FR210_not_found: an unknown URL renders the marketing shell with links to Home and the docs', async () => {
    await renderRoute('/no-such-page')

    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
    expect(screen.getByTestId('marketing-header')).toBeInTheDocument()
    const main = within(screen.getByRole('main'))
    expect(main.getByRole('link', { name: 'Go to the home page' })).toHaveAttribute('href', '/')
    expect(main.getByRole('link', { name: /^Read the docs/ })).toHaveAttribute('href', DOCS_URL)
  })
})

describe('FR-221 metadata', () => {
  // `(…)` is glob syntax, so list every layout and pick the marketing ones by key.
  const layouts = import.meta.glob<{ metadata?: Metadata }>('../../app/**/layout.tsx', { eager: true })

  function layoutFor(path: string) {
    const dir = path === '/' ? '(home)' : path.slice(1)
    return layouts[`../../app/(marketing)/${dir}/layout.tsx`]
  }

  it.each(marketingPaths.map((p) => [p]))('FR221_FR546_metadata: %s has a server layout with title, description, Open Graph and Twitter', (path) => {
    const metadata = layoutFor(path)?.metadata
    const page = marketingPages[path]

    expect(metadata, `no metadata for ${path}`).toBeDefined()
    expect(metadata?.title).toEqual({ absolute: page.title })
    expect(page.title).toBe(path === '/' ? 'Tevrin — AI workflows you can watch, approve and ship.' : `${page.name} · Tevrin`)
    expect(metadata?.description).toBe(page.description)
    expect(metadata?.openGraph).toMatchObject({ title: page.title, url: path, images: [expect.objectContaining({ url: '/og.png' })] })
    expect(metadata?.twitter).toMatchObject({ card: 'summary_large_image', images: ['/og.png'] })
  })
})

describe('FR-545 no repository links or self-hosting on any marketing route', () => {
  it.each(marketingPaths.map((p) => [p]))(
    'FR545_route_content: %s links nowhere on github.com/BenFielder1 or /self-host, and never says self-host or open source',
    async (path) => {
      await renderMarketing(path)

      const hrefs = Array.from(document.querySelectorAll('a[href]')).map((a) => a.getAttribute('href') ?? '')
      expect(hrefs.filter((h) => /github\.com\/BenFielder1/i.test(h))).toEqual([])
      expect(hrefs.filter((h) => h.startsWith('/self-host'))).toEqual([])
      const text = document.body.textContent
      expect(text).not.toMatch(/self[\s-]?host/i)
      expect(text).not.toMatch(/open[\s-]?source/i)
    },
  )
})

describe('FR-596 no Ollama on any marketing route', () => {
  it.each(marketingPaths.map((p) => [p]))('FR596_route_content: %s never mentions Ollama', async (path) => {
    await renderMarketing(path)

    expect(document.body.innerHTML).not.toMatch(/ollama/i)
  })
})

/** D-1.0.0-98: the hosted service has no Fake provider (FR-157), so no sentence offers it as a free way to try Tevrin. */
const fakeOfferPattern = /Fake[^.]*\b(free|no cost|no key|try|trying)\b|\b(free|no cost|no key|try|trying)\b[^.]*\bFake\b/i

describe('D-1.0.0-98 no Fake provider offer on any marketing route', () => {
  it.each(marketingPaths.map((p) => [p]))('D_1_0_0_98_FR562_no_fake_offer: %s never pairs "Fake" with free, no cost or try', async (path) => {
    await renderMarketing(path)

    expect(document.body.textContent).not.toMatch(fakeOfferPattern)
  })
})
