import { expect, test, type Locator, type Page } from '@playwright/test'

import { registerViaApi } from './support/api.ts'

/**
 * 0.6.0 M41: the marketing site and the root/auth routing (FR-210, FR-211, FR-221, §4.32). Visitors use a fresh
 * (signed-out) context; signed-in rows sign in through the testing seam (FR-539). 1.0.0 M112 (FR-543–FR-546, FR-562):
 * the product pages, /pricing and /demo are added, /self-host is gone (308 to /), and the header is FR-546's.
 */

/** FR-546, FR-542: the tagline is the §7.1 headline; the h1 is two-tone (FR-555), so its name is both lines. */
const HERO = 'AI workflows you can watch, approve and ship.'
const HERO_H1 = `${HERO} Agents do the work. You decide at the gates.`
/** FR-542: the home page's nine section ids, in order. */
const HOME_SECTIONS = ['hero', 'proof', 'workflow', 'packs', 'control', 'developers', 'build', 'changes', 'closing']

function header(page: Page) {
  return page.getByTestId('marketing-header')
}

/**
 * Every marketing route (src/lib/app-paths.ts `marketingPaths`) with its h1's accessible name and its first line
 * (FR-555: a two-tone h1 holds a muted second line, so the name is both lines; content/headings.ts and product*.ts).
 */
const MARKETING_ROUTES: readonly (readonly [path: string, h1: string, first: string])[] = [
  ['/', HERO_H1, HERO],
  ['/product', 'Tevrin Engine and Tevrin Build Agents do the work. You decide at the gates.', 'Tevrin Engine and Tevrin Build'],
  ['/product/engine', 'Design agent workflows. Run them with you at the gates.', 'Design agent workflows.'],
  ['/product/packs', 'Five ready-made workflows. Each one stops where a person decides.', 'Five ready-made workflows.'],
  ['/product/marketplace', 'Share a workflow. Publicly, or with the people you invite.', 'Share a workflow.'],
  ['/product/developers', 'Run workflows from your own app. OAuth credentials and a consumer API.', 'Run workflows from your own app.'],
  ['/product/build', 'From idea to release. With a gate between each phase.', 'From idea to release.'],
  ['/how-it-works', 'How Tevrin works Build and run a workflow, or take an idea to a release.', 'How Tevrin works'],
  ['/integrations', 'Works with the tools you already use', 'Works with the tools you already use'],
  ['/security', 'Security at Tevrin', 'Security at Tevrin'],
  ['/faq', 'Frequently asked questions', 'Frequently asked questions'],
  ['/changelog', 'Changelog', 'Changelog'],
  ['/pricing', 'Free while in preview', 'Free while in preview'],
  ['/demo', 'Sample run A job application, from the posting to your decision.', 'Sample run'],
]

/** A regular expression matching `text` literally. */
function literal(text: string): RegExp {
  return new RegExp(text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))
}

for (const width of [375, 1440]) {
  test(`FR210_above_the_fold: every marketing route for a visitor shows the h1, Get started and Sign in without scrolling at ${String(width)} px`, async ({ browser }) => {
    const context = await browser.newContext({ viewport: { width, height: 800 } })
    try {
      const page = await context.newPage()
      const consoleErrors: string[] = []
      page.on('console', (message) => {
        // SPEC §6: the visitor's 401 from /api/auth/me is expected. The app never logs it; only the browser's own
        // network line for that request is tolerated.
        if (message.type() === 'error' && !message.location().url.endsWith('/api/auth/me')) {
          consoleErrors.push(`${page.url()}: ${message.text()}`)
        }
      })
      for (const [path, h1] of MARKETING_ROUTES) {
        await page.goto(path)

        expect(new URL(page.url()).pathname, path).toBe(path)
        await expect(page.getByRole('heading', { level: 1, name: h1, exact: true }), path).toBeInViewport()
        await expect(header(page).getByRole('link', { name: 'Get started', exact: true }), path).toBeInViewport()
        await expect(header(page).getByRole('link', { name: 'Sign in', exact: true }), path).toBeInViewport()
        expect(await page.evaluate(() => window.scrollY), path).toBe(0)
      }
      expect(consoleErrors).toEqual([])
    } finally {
      await context.close()
    }
  })
}

test('§8_lcp_in_html: every marketing route has its h1 text in the server-rendered HTML', async ({ request }) => {
  for (const [path, , first] of MARKETING_ROUTES) {
    const response = await request.get(path)
    expect(response.status(), path).toBe(200)
    // The h1 opens with its first line as text (a two-tone h1's second line follows in a span, FR-555).
    expect(await response.text(), path).toMatch(new RegExp(`<h1[^>]*>${literal(first).source}`))
  }
})

test('§8_same_origin: marketing routes request nothing from a third-party origin', async ({ page, baseURL }) => {
  const host = new URL(baseURL ?? 'http://localhost:3000').host
  const thirdParty: string[] = []
  page.on('request', (request) => {
    const url = new URL(request.url())
    // data: and blob: URLs aren't network requests to an origin.
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== host) {
      thirdParty.push(`${page.url()} -> ${request.url()}`)
    }
  })
  for (const [path, h1] of MARKETING_ROUTES) {
    await page.goto(path)
    await expect(page.getByRole('heading', { level: 1, name: h1, exact: true }), path).toBeVisible()
    await page.waitForLoadState('networkidle')
  }
  expect(thirdParty).toEqual([])
})

/** `target` has keyboard focus and shows the focus indicator (SPEC §8, FR-205: a 2 px outline in the focus colour). */
async function expectVisibleFocus(target: Locator, what: string) {
  await expect(target, what).toBeFocused()
  const indicator = await target.evaluate((el) => {
    const style = getComputedStyle(el)
    return { focusVisible: el.matches(':focus-visible'), outline: style.outlineStyle, width: style.outlineWidth }
  })
  expect(indicator.focusVisible, what).toBe(true)
  expect(indicator.outline, what).not.toBe('none')
  expect(indicator.width, what).not.toBe('0px')
}

test('§8_header_keyboard, FR-585: at 1440 px Tab goes skip link, logo, Product, Developers, Resources, Pricing, Sign in, Get started, each with visible focus', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
  try {
    const page = await context.newPage()
    await page.goto('/product')
    const bar = header(page)
    await expect(bar.getByRole('link', { name: 'Get started', exact: true })).toBeVisible()

    // FR-585: the groups are disclosure buttons (closed panels hold no Tab stops); Pricing is a plain link.
    const order: [string, Locator][] = [
      ['skip link', page.getByRole('link', { name: 'Skip to content', exact: true })],
      ['logo', bar.getByRole('link', { name: 'Tevrin home', exact: true })],
      ...['Product', 'Developers', 'Resources'].map((name): [string, Locator] => [name, bar.getByRole('button', { name, exact: true })]),
      ['Pricing', bar.getByRole('link', { name: 'Pricing', exact: true })],
      ['Sign in', bar.getByRole('link', { name: 'Sign in', exact: true })],
      ['Get started', bar.getByRole('link', { name: 'Get started', exact: true })],
    ]
    for (const [what, target] of order) {
      await page.keyboard.press('Tab')
      await expectVisibleFocus(target, what)
    }
  } finally {
    await context.close()
  }
})

test('FR585_header_disclosure_keyboard: Enter opens Product, its links are reachable, Escape closes it and returns focus to its button', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
  try {
    const page = await context.newPage()
    await page.goto('/product')
    const bar = header(page)
    const product = bar.getByRole('button', { name: 'Product', exact: true })
    const panel = bar.getByTestId('nav-panel-product')
    await expect(product).toHaveAttribute('aria-expanded', 'false')
    await expect(panel).toBeHidden()

    await product.focus()
    await page.keyboard.press('Enter')
    await expect(product).toHaveAttribute('aria-expanded', 'true')
    await expect(panel).toBeVisible()
    for (const name of ['Engine', 'Build', 'Packs', 'Marketplace']) {
      await expect(panel.getByRole('link', { name, exact: true })).toBeVisible()
    }
    await page.keyboard.press('Tab')
    await expect(panel.getByRole('link', { name: 'Engine', exact: true })).toBeFocused()

    await page.keyboard.press('Escape')
    await expect(product).toHaveAttribute('aria-expanded', 'false')
    await expect(panel).toBeHidden()
    await expect(product).toBeFocused()
  } finally {
    await context.close()
  }
})

test('§8_footer_theme_keyboard: arrow keys in the footer Theme selector switch the page between light and dark', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, colorScheme: 'light' })
  try {
    const page = await context.newPage()
    await page.goto('/product')
    const theme = page.getByTestId('marketing-footer').getByRole('group', { name: 'Theme' })
    const html = page.locator('html')
    const system = theme.getByRole('radio', { name: 'System', exact: true })
    const light = theme.getByRole('radio', { name: 'Light', exact: true })
    const dark = theme.getByRole('radio', { name: 'Dark', exact: true })
    await expect(system).toBeChecked()
    await expect(html).toHaveClass(/\blight\b/)

    await system.focus()
    await page.keyboard.press('ArrowRight')
    await expect(light).toBeFocused()
    await expect(light).toBeChecked()
    await expect(html).toHaveClass(/\blight\b/)

    await page.keyboard.press('ArrowRight')
    await expect(dark).toBeFocused()
    await expect(dark).toBeChecked()
    await expect(html).toHaveClass(/\bdark\b/)
    await expect(html).not.toHaveClass(/\blight\b/)
    // The focused option's label shows the focus ring (has-focus-visible outline).
    expect(await dark.evaluate((el) => getComputedStyle(el.closest('label') ?? el).outlineStyle)).not.toBe('none')

    await page.keyboard.press('ArrowLeft')
    await expect(light).toBeChecked()
    await expect(html).toHaveClass(/\blight\b/)
    await expect(html).not.toHaveClass(/\bdark\b/)
  } finally {
    await context.close()
  }
})

test('FR211_signed_in_root: / sends a signed-in user to /home', async ({ page, context }) => {
  await registerViaApi(context, 'mkroot', 'Mara Root')

  await page.goto('/')

  await expect(page).toHaveURL(/\/home$/)
  await expect(page.getByRole('heading', { level: 1, name: 'Welcome, Mara', exact: true })).toBeVisible()
})

test('FR210_open_app: /product signed in stays on /product and the header shows Open app', async ({ page, context }) => {
  await registerViaApi(context, 'mkproduct')

  await page.goto('/product')

  await expect(header(page).getByRole('link', { name: 'Open app', exact: true })).toBeVisible()
  await expect(header(page).getByRole('link', { name: 'Sign in', exact: true })).toHaveCount(0)
  await expect(page).toHaveURL(/\/product$/)
})

// FR-538: /login and /register are redirect pages to api's sign-in start, which goes on to the auth host (or, when it can't
// be reached, back to /login?error=SIGN_IN_FAILED). These check where the browser is sent; M110: real flow through auth.
const signInStart = (page: Page, search: string) => page.waitForRequest((r) => r.url().endsWith(`/api/auth/signin${search}`))

test('§4.32, §4.123: /login?returnUrl=https://evil.example starts the sign-in for /home (open-redirect guard)', async ({ page }) => {
  const started = signInStart(page, '?returnUrl=%2Fhome')
  await page.goto('/login?returnUrl=https%3A%2F%2Fevil.example')
  await started
})

for (const [path, returnUrl] of [
  ['/build', '%2Fbuild'],
  ['/home', '%2Fhome'],
] as const) {
  test(`§4.32, FR-538: ${path} signed out goes through /login to the sign-in start with returnUrl=${returnUrl}`, async ({ page }) => {
    const started = signInStart(page, `?returnUrl=${returnUrl}`)
    await page.goto(path)
    await started
  })
}

test('FR210_get_started, FR-538: Get started opens /register, which starts the sign-in with prompt=create', async ({ page }) => {
  await page.goto('/')
  const started = signInStart(page, '?returnUrl=%2Fhome&prompt=create')

  await header(page).getByRole('link', { name: 'Get started', exact: true }).click()

  await started
})

test('FR210_mobile_menu_keyboard: open with the keyboard, Tab stays in the sheet, Escape closes it and focus returns', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 375, height: 800 } })
  try {
    const page = await context.newPage()
    await page.goto('/product')
    const button = header(page).getByRole('button', { name: 'Open menu' })
    await expect(button).toBeVisible()

    await button.focus()
    await page.keyboard.press('Enter')
    const sheet = page.getByRole('dialog', { name: 'Menu' })
    await expect(sheet).toBeVisible()
    for (let i = 0; i < 12; i++) {
      await page.keyboard.press('Tab')
      expect(await sheet.evaluate((el) => el.contains(document.activeElement))).toBe(true)
    }

    await page.keyboard.press('Escape')

    await expect(sheet).toHaveCount(0)
    await expect(button).toBeFocused()
  } finally {
    await context.close()
  }
})

test('FR221_robots_and_sitemap: robots.txt and sitemap.xml return 200 with the marketing routes on this host', async ({ request, baseURL }) => {
  const origin = new URL(baseURL ?? 'http://localhost:3000').origin

  const robots = await request.get('/robots.txt')
  expect(robots.status()).toBe(200)
  const robotsText = await robots.text()
  expect(robotsText).toContain('Allow: /product')
  expect(robotsText).toContain('Allow: /login')
  expect(robotsText).toContain('Disallow: /build')
  expect(robotsText).toContain(`Sitemap: ${origin}/sitemap.xml`)

  const sitemap = await request.get('/sitemap.xml')
  expect(sitemap.status()).toBe(200)
  const sitemapText = await sitemap.text()
  for (const [path] of MARKETING_ROUTES) {
    expect(sitemapText).toContain(`<loc>${origin}${path}</loc>`)
  }
  // FR-545, FR-546: /self-host is no longer a marketing route.
  expect(sitemapText).not.toContain('/self-host')
})

test('FR545_self_host_redirect: /self-host answers 308 to / with the query kept, and / has no repository link', async ({ request, page }) => {
  const response = await request.get('/self-host?from=old-link', { maxRedirects: 0 })
  expect(response.status()).toBe(308)
  expect(response.headers().location).toBe('/?from=old-link')

  await page.goto('/self-host')
  await expect(page).toHaveURL(/\/$/)
  await expect(page.locator('a[href*="github.com/BenFielder1"]')).toHaveCount(0)
})

test('FR221_noindex: app routes send X-Robots-Tag: noindex; marketing and auth routes do not', async ({ request }) => {
  expect((await request.get('/build', { maxRedirects: 0 })).headers()['x-robots-tag']).toBe('noindex')
  for (const path of ['/', '/product', '/login', '/register']) {
    expect((await request.get(path)).headers()['x-robots-tag'], path).toBeUndefined()
  }
})

test('FR218_faq_keyboard: Tab to a question, Enter and Space toggle it, ArrowDown and End move between questions', async ({ page }) => {
  await page.goto('/faq')
  const first = page.getByRole('button', { name: 'What is Tevrin?', exact: true })
  // FR-547: the second question is the Engine and Build one.
  const second = page.getByRole('button', { name: 'What’s the difference between Tevrin Engine and Tevrin Build?', exact: true })
  const last = page.getByRole('button', { name: 'Was it called AIDE?', exact: true })
  await expect(first).toBeVisible()

  // Tab from the main landmark (the skip link's target) to the first question.
  await page.getByRole('main').focus()
  for (let i = 0; i < 20 && !(await first.evaluate((el) => el === document.activeElement)); i++) {
    await page.keyboard.press('Tab')
  }
  await expect(first).toBeFocused()

  await page.keyboard.press('Enter')
  await expect(first).toHaveAttribute('aria-expanded', 'true')
  await expect(page.getByRole('region', { name: 'What is Tevrin?' })).toBeVisible()
  await page.keyboard.press('Space')
  await expect(first).toHaveAttribute('aria-expanded', 'false')
  await expect(page.getByRole('region', { name: 'What is Tevrin?' })).toBeHidden()

  await page.keyboard.press('ArrowDown')
  await expect(second).toBeFocused()
  await page.keyboard.press('End')
  await expect(last).toBeFocused()
})

/** The running CSS/Web animations inside the How it works lifecycle diagram. */
async function runningDiagramAnimations(page: Page): Promise<number> {
  const diagram = page.getByTestId('lifecycle-diagram')
  await expect(diagram).toBeVisible()
  return diagram.evaluate((el) => el.getAnimations({ subtree: true }).filter((a) => a.playState === 'running').length)
}

test('FR214_reduced_motion: the lifecycle diagram animates normally and not at all with prefers-reduced-motion', async ({ browser }) => {
  for (const [reducedMotion, expectRunning] of [
    ['no-preference', true],
    ['reduce', false],
  ] as const) {
    const context = await browser.newContext({ reducedMotion })
    try {
      const page = await context.newPage()
      await page.goto('/how-it-works')
      const running = await runningDiagramAnimations(page)
      if (expectRunning) {
        expect(running, reducedMotion).toBeGreaterThan(0)
      } else {
        expect(running, reducedMotion).toBe(0)
      }
    } finally {
      await context.close()
    }
  }
})

/** The hero run's drawing (FR-559) and its running animations. */
async function heroRunAnimations(page: Page): Promise<number> {
  const run = page.getByRole('img', { name: 'A sample job-application run, waiting for your approval', exact: true })
  await expect(run).toBeVisible()
  return run.evaluate((el) => el.getAnimations({ subtree: true }).filter((a) => a.playState === 'running').length)
}

test('FR559_reduced_motion: with prefers-reduced-motion the hero run is a still frame waiting at Review and send it yourself', async ({ browser }) => {
  const context = await browser.newContext({ reducedMotion: 'reduce' })
  try {
    const page = await context.newPage()
    await page.goto('/')
    expect(await heroRunAnimations(page)).toBe(0)
    const review = page.locator('[data-hero-stage="review"]')
    await expect(review.locator('[data-hero-show="current"]').filter({ hasText: 'Waiting for you' })).toHaveCSS('opacity', '1')
    await expect(review.locator('[data-hero-show="current"]').filter({ hasText: 'Approve' })).toHaveCSS('opacity', '1')
    await expect(page.locator('[data-hero-stage="track"] [data-hero-show="pending"]').last()).toHaveCSS('opacity', '1')
  } finally {
    await context.close()
  }
})

test('FR559_animates: without a motion preference the hero run animates (CSS only), and it is not a link or a control', async ({ browser }) => {
  const context = await browser.newContext({ reducedMotion: 'no-preference' })
  try {
    const page = await context.newPage()
    await page.goto('/')
    await expect.poll(() => heroRunAnimations(page)).toBeGreaterThan(0)
    const run = page.getByTestId('hero-run')
    await expect(run.locator('a, button, input, [tabindex]')).toHaveCount(0)
  } finally {
    await context.close()
  }
})

test('FR542_sections: / has the nine sections in order, the hero buttons and docs link, and "Free while in preview" in the hero and closing', async ({ page }) => {
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1, name: HERO_H1, exact: true })).toBeVisible()

  expect(await page.locator('main section[id]').evaluateAll((els) => els.map((el) => el.id))).toEqual(HOME_SECTIONS)
  const hero = page.locator('#hero')
  await expect(hero.getByRole('link', { name: 'Get started', exact: true })).toHaveAttribute('href', '/register')
  await expect(hero.getByRole('link', { name: 'Run a sample', exact: true })).toHaveAttribute('href', '/demo')
  await expect(hero.getByRole('link', { name: /^Read the docs/ })).toHaveAttribute('target', '_blank')
  await expect(hero).toContainText('Free while in preview')
  await expect(page.locator('#closing')).toContainText('Free while in preview')
  await expect(page.locator('#proof').getByRole('link', { name: 'A sample run you can play without an account', exact: true })).toHaveAttribute('href', '/demo')
})

test('FR542_workflow_tabs: the Design, Rules and Run tabs switch with the arrow keys', async ({ page }) => {
  await page.goto('/')
  const workflow = page.locator('#workflow')
  const design = workflow.getByRole('tab', { name: 'Design', exact: true })
  await design.click()
  await page.keyboard.press('ArrowRight')

  await expect(workflow.getByRole('tab', { name: 'Rules', exact: true })).toHaveAttribute('aria-selected', 'true')
  await expect(workflow.getByRole('tabpanel')).toContainText('Check the work with rules')
})

test('FR542_FR543_pack_card: a Home pack card opens its section on /product/packs', async ({ page }) => {
  await page.goto('/')

  await page.locator('#packs').getByRole('link', { name: /The Job applications pack/ }).click()

  await expect(page).toHaveURL(/\/product\/packs#job-applications$/)
})

test('FR561_demo: a visitor plays the sample run to the gate, approves, and reaches the end, with no API call from the replay', async ({ page }) => {
  const apiCalls: string[] = []
  page.on('request', (request) => {
    const url = new URL(request.url())
    // The marketing shell's own session check (FR-210) runs on every marketing page; the replay itself calls nothing.
    if (url.pathname.startsWith('/api/') && url.pathname !== '/api/auth/me') {
      apiCalls.push(url.pathname)
    }
  })
  await page.goto('/demo')
  await expect(page.getByTestId('demo-notice')).toHaveText('A sample run with example data. No account needed.')

  await page.getByRole('button', { name: 'Play', exact: true }).click()

  const gate = page.getByTestId('demo-gate-card')
  await expect(gate).toBeVisible({ timeout: 20_000 })
  await expect(gate.getByRole('heading', { name: 'Review and send it yourself' })).toBeVisible()
  await expect(page.getByTestId('demo-run-header').getByRole('img', { name: 'Run 6 of 8 stages done, waiting for you' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Next step', exact: true })).toBeDisabled()

  await gate.getByRole('button', { name: 'Reject', exact: true }).click()
  await expect(page.getByTestId('demo-rejected')).toContainText('Tailor the CV')
  await page.getByRole('button', { name: 'Approve instead', exact: true }).click()

  const end = page.getByTestId('demo-end')
  await expect(end).toBeVisible({ timeout: 20_000 })
  await expect(end.getByRole('heading', { level: 2, name: 'That’s a Tevrin run. Build your own.' })).toBeVisible()
  await expect(end.getByRole('link', { name: 'Get started', exact: true })).toHaveAttribute('href', '/register')
  await expect(page.getByTestId('demo-run-header').getByRole('img', { name: 'Run done, 8 of 8 stages done' })).toBeVisible()
  expect(apiCalls).toEqual([])
})

test('FR563_copy_setup_prompt: the developers section copies the setup prompt and says Copied', async ({ browser, browserName }) => {
  // Clipboard permissions can only be granted in Chromium (the CI browser).
  test.skip(browserName !== 'chromium', 'clipboard permissions are Chromium-only')
  const context = await browser.newContext({ permissions: ['clipboard-read', 'clipboard-write'] })
  try {
    const page = await context.newPage()
    await page.goto('/')
    const developers = page.locator('#developers')

    await developers.getByRole('button', { name: 'Copy setup prompt', exact: true }).click()

    await expect(developers.getByRole('status').filter({ hasText: 'Copied' })).toBeVisible()
    const text = await page.evaluate(() => navigator.clipboard.readText())
    expect(text).toContain('https://docs.tevrin.dev/reference/consumer-api/')
    expect(text).not.toMatch(/github\.com|self[\s-]?host/i)
  } finally {
    await context.close()
  }
})
