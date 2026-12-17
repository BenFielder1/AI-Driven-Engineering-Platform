import { expect, test, type Page } from '@playwright/test'

import { registerViaApi, signInViaSeam } from './support/api.ts'

/**
 * FR-584, SPEC §7.3: the sidebar's collapsible groups in a real browser. The groups are disclosure buttons with
 * `aria-expanded`; a choice is kept in the `tevrin.nav` cookie (`src/features/shell/use-nav-groups.ts`, e.g.
 * `admin:0`, URI-encoded); the group holding the current page is open on first paint whatever the cookie says, and the
 * page has exactly one `aria-current="page"` link. This file runs in the a11y project (its name ends in `.a11y.spec.ts`),
 * which is where CI exposes the seeded Admin (E2E_ADMIN_EMAIL, E2E_ADMIN_PASSWORD).
 */

const NAV_COOKIE = 'tevrin.nav'

declare global {
  interface Window {
    /** The Admin group's `data-open` when the sidebar first put it in the DOM (recorded before any paint). */
    __adminGroupFirstOpen?: string | null
  }
}

function sidebar(page: Page) {
  return page.getByRole('complementary', { name: 'Sidebar' })
}

/** The sidebar group button whose label starts with `name` (a closed group's badge adds to its name). */
function groupButton(page: Page, name: string) {
  return sidebar(page).getByRole('button', { name: new RegExp(`^${name}`) })
}

test('FR584_admin_group_open_on_first_paint: with Admin closed in the cookie, /admin/users opens the Admin group first time and one link is the current page', async ({
  browser,
  baseURL,
}) => {
  const email = process.env.E2E_ADMIN_EMAIL
  const adminPassword = process.env.E2E_ADMIN_PASSWORD
  test.skip(!email || !adminPassword, 'needs E2E_ADMIN_EMAIL and E2E_ADMIN_PASSWORD (an Admin account on the target)')
  // 1440 px: the full-width sidebar, whose groups have headings (the icon rail has dividers instead).
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
  try {
    await signInViaSeam(context, email ?? '', { password: adminPassword })
    await context.addCookies([{ name: NAV_COOKIE, value: encodeURIComponent('admin:0'), url: baseURL ?? 'http://localhost:3000' }])
    // Record the Admin group's state the moment the shell inserts it: MutationObserver callbacks run before the next
    // paint, so a group that the cookie drew closed and an effect opened later would be caught as "false".
    await context.addInitScript(() => {
      window.__adminGroupFirstOpen = undefined
      const observer = new MutationObserver(() => {
        const group = document.querySelector('aside[aria-label="Sidebar"] [data-section="admin"]')
        if (group) {
          window.__adminGroupFirstOpen = group.getAttribute('data-open')
          observer.disconnect()
        }
      })
      observer.observe(document, { childList: true, subtree: true })
    })
    const page = await context.newPage()
    await page.goto('/admin/users')

    await expect(page.getByRole('heading', { level: 1, name: 'Admin', exact: true })).toBeVisible({ timeout: 20_000 })
    expect(await page.evaluate(() => window.__adminGroupFirstOpen)).toBe('true')
    await expect(groupButton(page, 'Admin')).toHaveAttribute('aria-expanded', 'true')
    await expect(sidebar(page).getByRole('list', { name: 'Admin' }).getByRole('link', { name: 'Users', exact: true })).toBeVisible()

    // Exactly one link marks the current page: the sidebar item (the Admin section tab is aria-current="true").
    const current = page.locator('a[aria-current="page"]')
    await expect(current).toHaveCount(1)
    await expect(current).toHaveText(/Users/)
    await expect(sidebar(page).getByRole('list', { name: 'Admin' }).locator('a[aria-current="page"]')).toHaveCount(1)
    // The cookie still says closed: the current page opened the group without rewriting the user's choice.
    const cookie = (await context.cookies()).find((c) => c.name === NAV_COOKIE)
    expect(decodeURIComponent(cookie?.value ?? '')).toBe('admin:0')
  } finally {
    await context.close()
  }
})

test('FR584_disclosure_keyboard: a group button toggles with Enter and Space, and aria-expanded follows', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
  try {
    await registerViaApi(context, 'navkeys')
    const page = await context.newPage()
    await page.goto('/build')
    await expect(page.getByRole('heading', { level: 1, name: 'Build projects', exact: true })).toBeVisible({ timeout: 20_000 })

    const settings = groupButton(page, 'Settings')
    const settingsList = sidebar(page).getByRole('list', { name: 'Settings' })
    await expect(settings).toHaveAttribute('aria-expanded', 'true')
    await expect(settingsList).toBeVisible()
    await expect(sidebar(page).getByRole('menu')).toHaveCount(0)

    await settings.focus()
    await page.keyboard.press('Enter')
    await expect(settings).toHaveAttribute('aria-expanded', 'false')
    await expect(settings).toBeFocused()
    // A closed group's links are out of the Tab order (inert).
    await expect(sidebar(page).locator('[data-section="settings"] [inert]')).toHaveCount(1)

    await page.keyboard.press('Space')
    await expect(settings).toHaveAttribute('aria-expanded', 'true')
    await expect(settingsList).toBeVisible()
    await expect(sidebar(page).locator('[data-section="settings"] [inert]')).toHaveCount(0)

    // The choice survives a reload (the tevrin.nav cookie), with no flash of the default state.
    await page.keyboard.press('Enter')
    await expect(settings).toHaveAttribute('aria-expanded', 'false')
    await page.reload()
    await expect(page.getByRole('heading', { level: 1, name: 'Build projects', exact: true })).toBeVisible({ timeout: 20_000 })
    await expect(groupButton(page, 'Settings')).toHaveAttribute('aria-expanded', 'false')
  } finally {
    await context.close()
  }
})
