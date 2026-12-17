import { expect, test, type Page } from '@playwright/test'

import { registerViaApi } from './support/api.ts'

/**
 * 0.6.0 M40: Home (`/home`) is the signed-in landing page (FR-207, §4.32 routing table), and the shell gained a Home item,
 * the theme and Docs in the user menu (FR-206, FR-204) and palette actions (FR-209). Users are made through the testing
 * sign-in seam (FR-539).
 */

test('FR207_home: a newly registered user lands on /home and sees the Get set up checklist', async ({ page, context }) => {
  await registerViaApi(context, 'home', 'Hana Home')
  await page.goto('/home')

  await expect(page).toHaveURL(/\/home$/)
  await expect(page.getByRole('heading', { level: 1, name: 'Welcome, Hana', exact: true })).toBeVisible()

  // §4.30: a fresh user has done none of the four items.
  const checklist = page.getByRole('region', { name: 'Get set up' })
  await expect(checklist).toBeVisible()
  await expect(checklist.getByTestId('checklist-progress')).toHaveText('0/4 done')

  // FR-527: Recent build projects is empty for a new user, with the create and import actions.
  const recent = page.getByRole('region', { name: 'Recent build projects' })
  await expect(recent.getByRole('heading', { name: 'No build projects yet' })).toBeVisible()
  await expect(recent.getByRole('link', { name: 'Create build project' })).toBeVisible()
})

test('FR207_home, FR538: /home signed out goes through /login?returnUrl=%2Fhome to the sign-in start for /home', async ({ page }) => {
  // The sign-in itself is on the auth host (M110: real flow through auth); here, only where the browser is sent.
  const started = page.waitForRequest((r) => r.url().endsWith('/api/auth/signin?returnUrl=%2Fhome'))
  await page.goto('/home')
  await started
})

async function openUserMenu(page: Page) {
  await expect(page.getByRole('menu')).toHaveCount(0)
  await page.getByRole('complementary', { name: 'Sidebar' }).getByRole('button', { name: /Account menu for/ }).click()
  await expect(page.getByRole('menu')).toBeVisible()
}

test('FR206_shell, FR209_palette: Home in the sidebar, theme and Docs in the user menu, and the palette actions', async ({
  page,
  context,
}) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await registerViaApi(context, 'shell')
  await page.goto('/build')
  await expect(page.getByRole('heading', { level: 1, name: 'Build projects', exact: true })).toBeVisible()

  // FR-206: the Home item goes to /home and becomes the current page.
  const sidebar = page.getByRole('complementary', { name: 'Sidebar' })
  await sidebar.getByRole('link', { name: 'Home', exact: true }).click()
  await expect(page).toHaveURL(/\/home$/)
  await expect(sidebar.getByRole('link', { name: 'Home', exact: true })).toHaveAttribute('aria-current', 'page')

  // FR-590, D-1.1.0-20: the user menu has no theme control (no system role either, FR-595); the theme is set in
  // Settings → Appearance and follows the account.
  await openUserMenu(page)
  await expect(page.getByRole('menu').getByRole('menuitemradio')).toHaveCount(0)
  await expect(page.getByRole('menu').getByText(/Role:/)).toHaveCount(0)
  await page.keyboard.press('Escape')
  await page.goto('/settings/appearance')
  const theme = page.getByRole('group', { name: 'Theme' })
  await theme.getByRole('radio', { name: 'Dark' }).check()
  await expect(page.locator('html')).toHaveClass(/(^|\s)dark(\s|$)/)
  await expect(page.getByText('Theme saved. It follows you to other browsers.')).toBeVisible()
  await theme.getByRole('radio', { name: 'Light' }).check()
  await expect(page.locator('html')).toHaveClass(/(^|\s)light(\s|$)/)
  await expect(page.getByText('Theme saved. It follows you to other browsers.')).toBeVisible()

  // FR-206: Docs opens in a new tab.
  await openUserMenu(page)
  const docs = page.getByRole('menu').getByRole('menuitem', { name: /^Docs/ })
  await expect(docs).toHaveAttribute('target', '_blank')
  await expect(docs).toHaveAttribute('rel', /noopener/)
  await page.keyboard.press('Escape')
  await expect(page.getByRole('menu')).toHaveCount(0)

  // FR-209: the palette's actions. "New build project" navigates; Switch theme applies at once.
  await page.goto('/build')
  await expect(page.getByRole('heading', { level: 1, name: 'Build projects', exact: true })).toBeVisible()
  await sidebar.getByRole('button', { name: 'Search pages' }).click()
  const palette = page.getByRole('dialog', { name: 'Command palette' })
  await expect(palette).toBeVisible()
  for (const action of ['Go to Home', 'New engine project', 'New build project', 'Import repository', 'Switch theme: Light', 'Switch theme: Dark', 'Switch theme: System']) {
    await expect(palette.getByRole('option', { name: action, exact: true })).toBeVisible()
  }
  await expect(palette.getByRole('option', { name: /^Open docs/ })).toBeVisible()
  await palette.getByRole('option', { name: 'Switch theme: Dark', exact: true }).click()
  await expect(palette).toHaveCount(0)
  await expect(page.locator('html')).toHaveClass(/(^|\s)dark(\s|$)/)

  await sidebar.getByRole('button', { name: 'Search pages' }).click()
  await expect(palette).toBeVisible()
  await palette.getByRole('option', { name: 'Go to Home', exact: true }).click()
  await expect(page).toHaveURL(/\/home$/)
  await expect(page.getByRole('heading', { level: 1, name: /^Welcome, / })).toBeVisible()
})
