// FR-197: copy that names the product says Tevrin (it said AIDE before 0.6.0); the assertions below use the new copy.
import { readFileSync } from 'node:fs'

import { AxeBuilder } from '@axe-core/playwright'
import { expect, test, type Browser, type Locator, type Page } from '@playwright/test'

import { A11Y_FIXTURE, type A11yFixture } from './support/a11y-fixture.ts'
import { lifecycleTargets, wizardTo } from './support/a11y-lifecycle-targets.ts'
import { settingsTargets } from './support/a11y-settings-targets.ts'
import { stackTargets } from './support/a11y-stack-targets.ts'
import { importTargets } from './support/a11y-import-targets.ts'
import { signInViaSeam } from './support/api.ts'

/**
 * NFR-A11Y: automated WCAG 2.2 AA checks (axe-core) on the core flows, in the light and the dark theme (the app
 * follows `prefers-color-scheme` by default), plus §8 "usable at 375 px width" (no horizontal page scroll).
 * One user and one released Fake + Local project (strict mode), created by a11y.setup.ts, give every page real content;
 * FR-564 (1.0.0 M116) adds the app pages restyled in PR 10, on an engine project the setup also creates.
 */

const WCAG_TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']

let cached: A11yFixture | undefined
/** Written by a11y.setup.ts (the `a11y-setup` project this project depends on); read lazily, after setup ran. */
function fixture(): A11yFixture {
  cached ??= JSON.parse(readFileSync(A11Y_FIXTURE, 'utf-8')) as A11yFixture
  return cached
}

interface Target {
  name: string
  path: () => string
  signedIn: boolean
  /** Visible once the page has loaded its data. */
  ready: (page: Page) => Locator
  prepare?: (page: Page) => Promise<void>
}

const targets: Target[] = [
  {
    // FR-538: /login redirects to the auth host's sign-in; with ?error= it stays to show the error and Try again. /register
    // always redirects (axe on the auth host's /account/signin and /account/register is M110's spec).
    name: 'login error',
    path: () => '/login?error=SIGN_IN_FAILED',
    signedIn: false,
    ready: (p) => p.getByRole('button', { name: 'Try again' }),
  },
  // FR-210, SPEC §8: every marketing page (shell, header, footer), signed out, in light and dark. 1.0.0 M112: the product
  // pages, /pricing and /demo (FR-543, FR-562); /self-host is gone (FR-545). Two-tone h1s (FR-555) are named by both lines.
  ...(
    [
      ['marketing home', '/', 'AI workflows you can watch, approve and ship. Agents do the work. You decide at the gates.'],
      ['marketing product', '/product', 'Tevrin Engine and Tevrin Build Agents do the work. You decide at the gates.'],
      ['marketing product engine', '/product/engine', 'Design agent workflows. Run them with you at the gates.'],
      ['marketing product packs', '/product/packs', 'Five ready-made workflows. Each one stops where a person decides.'],
      ['marketing product marketplace', '/product/marketplace', 'Share a workflow. Publicly, or with the people you invite.'],
      ['marketing product developers', '/product/developers', 'Run workflows from your own app. OAuth credentials and a consumer API.'],
      ['marketing product build', '/product/build', 'From idea to release. With a gate between each phase.'],
      ['marketing how it works', '/how-it-works', 'How Tevrin works Build and run a workflow, or take an idea to a release.'],
      ['marketing integrations', '/integrations', 'Works with the tools you already use'],
      ['marketing security', '/security', 'Security at Tevrin'],
      ['marketing faq', '/faq', 'Frequently asked questions'],
      ['marketing changelog', '/changelog', 'Changelog'],
      ['marketing pricing', '/pricing', 'Free while in preview'],
      ['marketing sample run', '/demo', 'Sample run A job application, from the posting to your decision.'],
      ['marketing 404', '/no-such-page', 'Page not found'],
    ] as const
  ).map(
    ([name, path, h1]): Target => ({
      name,
      path: () => path,
      signedIn: false,
      ready: (p) => p.getByRole('heading', { level: 1, name: h1, exact: true }),
    }),
  ),
  {
    // FR-561: the sample run stopped at its gate (the gate card, the Why panel open, the application pack's Markdown).
    name: 'marketing sample run at the gate',
    path: () => '/demo',
    signedIn: false,
    ready: (p) => p.getByRole('button', { name: 'Next step', exact: true }),
    prepare: async (p) => {
      for (let i = 0; i < 6; i++) {
        await p.getByRole('button', { name: 'Next step', exact: true }).click()
      }
      const gate = p.getByTestId('demo-gate-card')
      await expect(gate).toBeVisible()
      await gate.getByRole('button', { name: 'Why', exact: true }).click()
      await gate.getByRole('button', { name: 'Open the application pack', exact: true }).click()
      await expect(p.getByRole('article', { name: 'Application pack v1' })).toBeVisible()
    },
  },
  {
    // FR-207: Home, the signed-in landing page (the checklist, Recent build projects with the fixture's projects, unread
    // notifications). SPEC §8: axe on /home in light and dark.
    name: 'home',
    path: () => '/home',
    signedIn: true,
    ready: (p) => p.getByRole('list', { name: 'Recent build projects' }),
  },
  {
    name: 'projects list',
    path: () => '/build',
    signedIn: true,
    ready: (p) => p.getByRole('link', { name: /E2E Accessibility/ }).first(),
  },
  {
    name: 'wizard (idea step, with errors)',
    path: () => '/build/new',
    signedIn: true,
    ready: (p) => p.getByRole('heading', { name: 'Step 1 of 8: Source' }),
    prepare: async (p) => {
      await p.getByRole('button', { name: 'Next' }).click()
      await expect(p.getByRole('heading', { name: 'Step 2 of 8: Project idea' })).toBeVisible()
      await p.getByRole('button', { name: 'Next' }).click()
      await expect(p.getByText('Check this step')).toBeVisible()
    },
  },
  {
    name: 'project overview',
    path: () => `/build/${fixture().projectId}`,
    signedIn: true,
    ready: (p) => p.getByRole('list', { name: 'Activity' }),
  },
  {
    name: 'artifact detail (plan steps)',
    path: () => `/build/${fixture().projectId}/artifacts/implementation_plan`,
    signedIn: true,
    ready: (p) => p.getByRole('region', { name: 'History' }),
  },
  {
    name: 'artifact diff',
    path: () => `/build/${fixture().diffProjectId}/artifacts/project_request`,
    signedIn: true,
    ready: (p) => p.getByRole('region', { name: 'History' }),
    prepare: async (p) => {
      const compare = p.getByRole('form', { name: 'Compare versions' })
      await compare.getByLabel('From version').selectOption('1')
      await compare.getByLabel('To version').selectOption('2')
      await compare.getByRole('button', { name: 'Compare' }).click()
      await expect(p.getByRole('table', { name: /^Changes from v1 to v2/ })).toBeVisible()
    },
  },
  {
    name: 'execution',
    path: () => `/build/${fixture().projectId}/execution`,
    signedIn: true,
    ready: (p) => p.getByRole('list', { name: 'Execution steps' }),
  },
  {
    // FR-259 (SPEC 0.6.1 §3.8): the Build check panel. The fixture project has a Fake Vercel preview target, so the
    // check before each review ran (and passed); the released project's Execution page shows the newest one.
    name: 'execution build check panel',
    path: () => `/build/${fixture().projectId}/execution`,
    signedIn: true,
    ready: (p) => p.getByRole('region', { name: 'Build check' }),
    prepare: async (p) => {
      await expect(p.getByTestId('build-check-summary')).toBeVisible()
    },
  },
  {
    name: 'review',
    path: () => `/build/${fixture().projectId}/review`,
    signedIn: true,
    ready: (p) => p.getByRole('heading', { name: /^Latest report: cycle/ }),
  },
  {
    name: 'settings (general)',
    path: () => `/build/${fixture().projectId}/settings/general`,
    signedIn: true,
    ready: (p) => p.getByRole('navigation', { name: 'Settings sections' }).getByRole('link', { name: 'General' }),
  },
  {
    name: 'settings (danger zone)',
    path: () => `/build/${fixture().projectId}/settings/danger`,
    signedIn: true,
    ready: (p) => p.getByRole('button', { name: 'Roll back…' }),
  },
  {
    name: 'notifications',
    path: () => '/notifications',
    signedIn: true,
    ready: (p) => p.getByRole('list', { name: 'Notifications' }),
  },
  {
    name: 'agent runs',
    path: () => `/build/${fixture().projectId}/runs`,
    signedIn: true,
    // FR-564: the shared table from 768 px, stacked rows (a list with the same name) below it, as at 375 px.
    ready: (p) => p.getByRole('table', { name: /^Agent runs, newest first/ }).or(p.getByRole('list', { name: /^Agent runs, newest first/ })),
  },
  // FR-564, FR-574 (1.0.0 M116): the restyled app pages, each in both themes: the gate inbox, the engine project's
  // overview, a run page (run header, graph, timeline, gate and failure states, agent role cards and artefacts), the
  // official pack page's role cards (FR-569), the apps list and the marketplace. a11y.setup.ts seeds the engine project.
  {
    name: 'gate inbox',
    path: () => '/gates',
    signedIn: true,
    ready: (p) => p.getByRole('heading', { level: 1, name: 'Gates', exact: true }),
  },
  {
    name: 'engine project overview',
    path: () => `/engine/${fixture().engineProjectId}`,
    signedIn: true,
    ready: (p) => p.getByRole('heading', { level: 1, name: /^E2E Accessibility engine/ }),
  },
  {
    name: 'engine run page',
    path: () => `/engine/${fixture().engineProjectId}/runs/${fixture().engineRunId}`,
    signedIn: true,
    ready: (p) => p.getByRole('list', { name: 'Agents in this run' }),
    prepare: async (p) => {
      await expect(p.getByRole('region', { name: 'Timeline', exact: true })).toBeVisible()
      await expect(p.getByRole('region', { name: 'Artifacts', exact: true })).toBeVisible()
    },
  },
  {
    name: 'engine pack page with role cards',
    path: () => `/engine/${fixture().engineProjectId}/pack`,
    signedIn: true,
    // FR-626 (1.1.0): the Pack page summary shows the pack's agents as one role card list.
    ready: (p) => p.getByRole('list', { name: 'Agents', exact: true }),
  },
  {
    name: 'apps list',
    path: () => '/apps',
    signedIn: true,
    ready: (p) => p.getByRole('heading', { level: 1, name: 'Apps', exact: true }),
  },
  {
    name: 'marketplace',
    path: () => '/marketplace',
    signedIn: true,
    ready: (p) => p.getByRole('heading', { level: 1, name: 'Marketplace', exact: true }),
  },
  ...lifecycleTargets(fixture),
  ...settingsTargets(),
  ...stackTargets(fixture),
  ...importTargets(fixture),
]

/**
 * NFR-A11Y2 (FR-53, FR-54): the 0.2.0 shell in its interactive states: the sidebar in project mode with the header's
 * live indicator and stage stepper (1440 px), the drawer opened at 375 px, the command palette (with its FR-209 Actions
 * group), and the user menu (which holds the theme choice and the Docs link since FR-206). Each state is checked in both
 * themes.
 */
interface ShellState {
  name: string
  path: () => string
  width: number
  ready: (page: Page) => Locator
  /** Opens the state under test; returns the element that must be visible when it is open. */
  open?: (page: Page) => Promise<Locator>
}

const shellStates: ShellState[] = [
  {
    name: 'sidebar in project mode, header and stage stepper (1440 px)',
    path: () => `/build/${fixture().projectId}/review`,
    width: 1440,
    ready: (p) => p.getByRole('navigation', { name: 'Lifecycle stages' }),
  },
  {
    name: 'sidebar collapsed to icons at lg (1100 px)',
    path: () => `/build/${fixture().projectId}/artifacts`,
    width: 1100,
    ready: (p) => p.getByRole('complementary', { name: 'Sidebar' }).getByRole('button', { name: 'Expand sidebar' }),
  },
  {
    name: 'mobile drawer open (375 px)',
    path: () => `/build/${fixture().projectId}`,
    width: 375,
    ready: (p) => p.getByRole('button', { name: 'Open navigation' }),
    open: async (p) => {
      await p.getByRole('button', { name: 'Open navigation' }).click()
      return p.getByTestId('mobile-drawer')
    },
  },
  {
    name: 'command palette open',
    path: () => '/build',
    width: 1440,
    ready: (p) => p.getByRole('heading', { level: 1, name: 'Build projects', exact: true }),
    open: async (p) => {
      await p.getByRole('complementary', { name: 'Sidebar' }).getByRole('button', { name: 'Search pages' }).click()
      return p.getByRole('dialog', { name: 'Command palette' })
    },
  },
  {
    name: 'user menu open',
    path: () => '/build',
    width: 1440,
    ready: (p) => p.getByRole('heading', { level: 1, name: 'Build projects', exact: true }),
    open: async (p) => {
      await p.getByRole('complementary', { name: 'Sidebar' }).getByRole('button', { name: /Account menu for/ }).click()
      return p.getByRole('menu')
    },
  },
]

for (const colorScheme of ['light', 'dark'] as const) {
  for (const state of shellStates) {
    test(`NFR-A11Y2: shell — ${state.name} has no WCAG 2.2 AA violations (${colorScheme} theme)`, async ({ browser }, testInfo) => {
      const context = await browser.newContext({
        colorScheme,
        storageState: fixture().storageState,
        viewport: { width: state.width, height: 900 },
      })
      try {
        const page = await context.newPage()
        await page.goto(state.path())
        await expect(state.ready(page)).toBeVisible({ timeout: 20_000 })
        if (state.open) {
          await expect(await state.open(page)).toBeVisible()
        }
        await expect(page.getByRole('status').filter({ hasText: /^Loading/ })).toHaveCount(0)
        const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze()
        const violations = results.violations.map((v) => ({
          id: v.id,
          impact: v.impact,
          help: v.help,
          nodes: v.nodes.map((n) => ({ target: n.target.join(' '), summary: n.failureSummary })),
        }))
        await testInfo.attach('axe-violations.json', {
          body: JSON.stringify({ state: state.name, colorScheme, violations }, null, 2),
          contentType: 'application/json',
        })
        expect(violations, JSON.stringify(violations, null, 2)).toEqual([])
        if (state.width === 375) {
          const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
          expect(overflow).toBeLessThanOrEqual(0)
        }
      } finally {
        await context.close()
      }
    })
  }
}

test('FR54, FR-584: the stage stepper is keyboard navigable and marks the stage on screen as its step, not the page', async ({ browser }) => {
  const context = await browser.newContext({ storageState: fixture().storageState, viewport: { width: 1440, height: 900 } })
  try {
    const page = await context.newPage()
    await page.goto(`/build/${fixture().projectId}/review`)
    const stepper = page.getByRole('navigation', { name: 'Lifecycle stages' })
    await expect(stepper).toBeVisible({ timeout: 20_000 })
    await expect(stepper.locator('[aria-current="step"]')).toContainText('Review')
    await expect(stepper.locator('[aria-current="page"]')).toHaveCount(0)
    const links = stepper.getByRole('link')
    await expect(links).toHaveCount(6)
    await links.first().focus()
    await page.keyboard.press('ArrowRight')
    await expect(links.nth(1)).toBeFocused()
    await page.keyboard.press('End')
    await expect(links.nth(5)).toBeFocused()
  } finally {
    await context.close()
  }
})

/** Tabs forward (at most `max` times) until focus is on or inside `target`; returns whether it got there. */
async function tabTo(page: Page, target: Locator, max = 60): Promise<boolean> {
  await target.evaluate((el) => {
    el.setAttribute('data-tab-target', '')
  })
  for (let i = 0; i < max; i++) {
    await page.keyboard.press('Tab')
    if (await page.evaluate(() => document.activeElement?.closest('[data-tab-target]') != null)) {
      await target.evaluate((el) => {
        el.removeAttribute('data-tab-target')
      })
      return true
    }
  }
  return false
}

test('NFR-A11Y2, FR-53: sidebar items are reachable by Tab and the active item has aria-current', async ({ browser }) => {
  const context = await browser.newContext({ storageState: fixture().storageState, viewport: { width: 1440, height: 900 } })
  try {
    const page = await context.newPage()
    await page.goto(`/build/${fixture().projectId}/artifacts`)
    const sidebar = page.getByRole('complementary', { name: 'Sidebar' })
    await expect(sidebar.getByRole('navigation', { name: 'Project sections' })).toBeVisible({ timeout: 20_000 })
    const current = sidebar.locator('a[aria-current="page"]')
    await expect(current).toHaveCount(1)
    await expect(current).toContainText('Artifacts')
    // From the top of the page: skip link, lockup, search, project switcher, then the project nav, in order.
    expect(await tabTo(page, sidebar.getByRole('navigation', { name: 'Project sections' }).getByRole('link').first())).toBe(true)
    expect(await tabTo(page, current)).toBe(true)
    await expect(current).toBeFocused()
    // FR-54: the stepper comes after the sidebar in Tab order, and its links are focusable.
    expect(await tabTo(page, page.getByRole('navigation', { name: 'Lifecycle stages' }))).toBe(true)
    await page.keyboard.press('Enter')
    await expect(page.getByRole('navigation', { name: 'Lifecycle stages' }).locator('[aria-current="step"]')).toHaveCount(1)
    // Navigating moves aria-current in the sidebar too (no stale active item), and it's the page's only one (FR-584).
    await expect(sidebar.locator('a[aria-current="page"]')).toHaveCount(1)
    await expect(page.locator('a[aria-current="page"]')).toHaveCount(1)
    await expect(sidebar.locator('a[aria-current="page"]')).not.toContainText('Artifacts')
  } finally {
    await context.close()
  }
})

test('FR-54: stepper ArrowLeft moves back, Home goes to the first stage and arrows stop at the ends', async ({ browser }) => {
  const context = await browser.newContext({ storageState: fixture().storageState, viewport: { width: 1440, height: 900 } })
  try {
    const page = await context.newPage()
    await page.goto(`/build/${fixture().projectId}/planning`)
    const stepper = page.getByRole('navigation', { name: 'Lifecycle stages' })
    await expect(stepper.locator('[aria-current="step"]')).toContainText('Planning', { timeout: 20_000 })
    const links = stepper.getByRole('link')
    await links.nth(2).focus()
    await page.keyboard.press('ArrowLeft')
    await expect(links.nth(1)).toBeFocused()
    await page.keyboard.press('Home')
    await expect(links.first()).toBeFocused()
    await page.keyboard.press('ArrowLeft')
    await expect(links.first()).toBeFocused()
    await page.keyboard.press('End')
    await page.keyboard.press('ArrowRight')
    await expect(links.nth(5)).toBeFocused()
  } finally {
    await context.close()
  }
})

/**
 * SPEC §8 0.4.0: from the layer heading (FR-114 moves focus there on every sub-step), Tab reaches the choice's radios, the
 * arrow keys move through them and Space chooses one.
 */
async function pickWithKeyboard(page: Page, choice: string, option: string) {
  const group = page.getByRole('group', { name: choice, exact: true })
  const target = group.getByRole('radio', { name: option, exact: true })
  await target.waitFor()
  const onAvailableRadio = () =>
    group.evaluate((el) => {
      const active = document.activeElement
      return active instanceof HTMLInputElement && active.type === 'radio' && el.contains(active) && !active.hasAttribute('aria-disabled')
    })
  for (let i = 0; i < 30 && !(await onAvailableRadio()); i++) {
    await page.keyboard.press('Tab')
  }
  expect(await onAvailableRadio(), `Tab reaches the ${choice} radios`).toBe(true)
  for (let i = 0; i < 8 && !(await target.evaluate((el) => el === document.activeElement)); i++) {
    await page.keyboard.press('ArrowDown')
  }
  await expect(target).toBeFocused()
  await page.keyboard.press('Space')
  await expect(target).toBeChecked()
}

/** Tab to Next and press Enter, then the next layer's heading is on screen. */
async function nextLayerWithKeyboard(page: Page, layer: string) {
  expect(await tabTo(page, page.getByRole('button', { name: 'Next', exact: true }))).toBe(true)
  await page.keyboard.press('Enter')
  await expect(page.getByRole('heading', { level: 3, name: layer, exact: true })).toBeVisible()
}

test('S8_FR114: the Stack step works by keyboard, and a disabled option stays focusable with its reason as its description', async ({ browser }) => {
  const context = await browser.newContext({ storageState: fixture().storageState })
  try {
    const page = await context.newPage()
    await page.goto('/build/new')
    await wizardTo(page, 5)

    // The kind of stack, then each layer, without the mouse.
    await page.getByRole('radio', { name: /^No stack \(general\)/ }).focus()
    await page.keyboard.press('ArrowDown')
    await expect(page.getByRole('radio', { name: /^Choose the stack/ })).toBeChecked()
    await expect(page.getByRole('heading', { level: 3, name: 'Frontend', exact: true })).toBeVisible()
    await pickWithKeyboard(page, 'Frontend', 'React + Vite')
    await nextLayerWithKeyboard(page, 'Backend')
    await pickWithKeyboard(page, 'Backend', 'ASP.NET Core')
    await nextLayerWithKeyboard(page, 'Data')

    // The option cards are named radio groups, and each card's text describes its radio.
    const data = page.getByRole('group', { name: 'Data', exact: true })
    await expect(data.getByRole('radio', { name: 'EF Core + PostgreSQL', exact: true })).toHaveAttribute('aria-describedby', /.+/)

    // The forbidden options: the disclosure opens by keyboard, and Tab goes on into them.
    const disclosure = data.locator('summary')
    await disclosure.focus()
    await page.keyboard.press('Enter')
    const prisma = data.getByRole('radio', { name: 'Prisma', exact: true })
    await expect(prisma).toBeVisible()
    await page.keyboard.press('Tab')
    const forbidden = data.locator('details input[type="radio"]').first()
    await expect(forbidden).toBeFocused()
    await expect(forbidden).toHaveAttribute('aria-disabled', 'true')

    // Prisma is reached with the arrow keys, its reason is its description, and Space doesn't choose it.
    for (let i = 0; i < 8 && !(await prisma.evaluate((el) => el === document.activeElement)); i++) {
      await page.keyboard.press('ArrowDown')
    }
    await expect(prisma).toBeFocused()
    await expect(prisma).toHaveAttribute('aria-disabled', 'true')
    await expect(prisma).toHaveAccessibleDescription(/Prisma needs Express, NestJS or Next\.js full-stack/)
    await page.keyboard.press('Space')
    await expect(prisma).not.toBeChecked()
    await expect(data.locator('input[type="radio"]:checked')).toHaveCount(0)
  } finally {
    await context.close()
  }
})

/**
 * NFR-A11Y2: Admin → Integrations needs an Admin (the first account on the cluster, seeded as admin@aide.local with a
 * generated password). Set E2E_ADMIN_EMAIL and E2E_ADMIN_PASSWORD to run it.
 */
for (const colorScheme of ['light', 'dark'] as const) {
  test(`NFR-A11Y2: admin integrations has no WCAG 2.2 AA violations (${colorScheme} theme)`, async ({ browser }, testInfo) => {
    const email = process.env.E2E_ADMIN_EMAIL
    const adminPassword = process.env.E2E_ADMIN_PASSWORD
    test.skip(!email || !adminPassword, 'needs E2E_ADMIN_EMAIL and E2E_ADMIN_PASSWORD (an Admin account on the target)')
    const context = await browser.newContext({ colorScheme })
    try {
      // FR-539: the testing seam signs in as the existing Admin (the password sign-in is on the auth host now).
      await signInViaSeam(context, email ?? '', { password: adminPassword })
      const page = await context.newPage()
      await page.goto('/admin/integrations')
      await expect(page.getByRole('heading', { level: 2, name: 'Integrations', exact: true })).toBeVisible({ timeout: 20_000 })
      await expect(page.getByRole('status').filter({ hasText: /^Loading/ })).toHaveCount(0)
      const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze()
      const violations = results.violations.map((v) => ({
        id: v.id,
        impact: v.impact,
        nodes: v.nodes.map((n) => ({ target: n.target.join(' '), summary: n.failureSummary })),
      }))
      await testInfo.attach('axe-violations.json', { body: JSON.stringify(violations, null, 2), contentType: 'application/json' })
      expect(violations, JSON.stringify(violations, null, 2)).toEqual([])
    } finally {
      await context.close()
    }
  })
}

async function open(browser: Browser, target: Target, colorScheme: 'light' | 'dark', width?: number) {
  const context = await browser.newContext({
    colorScheme,
    ...(target.signedIn ? { storageState: fixture().storageState } : {}),
    ...(width ? { viewport: { width, height: 800 } } : {}),
  })
  const page = await context.newPage()
  await page.goto(target.path())
  await expect(target.ready(page)).toBeVisible({ timeout: 20_000 })
  await target.prepare?.(page)
  // Let late queries settle (no pending "Loading…" status regions).
  await expect(page.getByRole('status').filter({ hasText: /^Loading/ })).toHaveCount(0)
  return { context, page }
}

for (const colorScheme of ['light', 'dark'] as const) {
  for (const target of targets) {
    test(`NFR-A11Y: ${target.name} has no WCAG 2.2 AA violations (${colorScheme} theme)`, async ({ browser }, testInfo) => {
      const { context, page } = await open(browser, target, colorScheme)
      try {
        expect(await page.evaluate(() => document.documentElement.classList.contains('dark'))).toBe(colorScheme === 'dark')
        const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze()
        const violations = results.violations.map((v) => ({
          id: v.id,
          impact: v.impact,
          help: v.help,
          nodes: v.nodes.map((n) => ({ target: n.target.join(' '), summary: n.failureSummary })),
        }))
        await testInfo.attach('axe-violations.json', {
          body: JSON.stringify({ page: target.name, colorScheme, violations }, null, 2),
          contentType: 'application/json',
        })
        expect(violations, JSON.stringify(violations, null, 2)).toEqual([])
      } finally {
        await context.close()
      }
    })
  }
}

for (const target of targets) {
  test(`§8: ${target.name} is usable at 375 px (no horizontal page scroll)`, async ({ browser }) => {
    const { context, page } = await open(browser, target, 'light', 375)
    try {
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
      // Name the widest offenders, so a failure says where the overflow comes from.
      const offenders = await page.evaluate(() => {
        const width = document.documentElement.clientWidth
        return [...document.querySelectorAll('body *')]
          .filter((e) => e.getBoundingClientRect().right > width + 0.5)
          .slice(-5)
          .map((e) => `<${e.tagName.toLowerCase()} class="${e.getAttribute('class') ?? ''}"> right=${e.getBoundingClientRect().right.toFixed(0)}px`)
      })
      expect(overflow, offenders.join(' | ')).toBeLessThanOrEqual(0)
    } finally {
      await context.close()
    }
  })
}
