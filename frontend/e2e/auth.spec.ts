// FR-197: copy that names the product says Tevrin (it said AIDE before 0.6.0); the assertions below use the new copy.
import { expect, test, type Page } from '@playwright/test'

import { registerViaApi } from './support/api.ts'

// FR-1, FR-536 end to end against a real API. Users are made through the testing sign-in seam (FR-539); registering and
// signing in through the auth host's pages is M110's spec.

async function openUserMenu(page: Page) {
  // Choosing a menu item closes the menu at once, and the trigger always reopens it (dropdown-menu.tsx); waiting for
  // any previous menu to be gone first just keeps the "menu visible" check below about the menu this click opened.
  await expect(page.getByRole('menu')).toHaveCount(0)
  await page.getByRole('button', { name: /Account menu for/ }).click()
  await expect(page.getByRole('menu')).toBeVisible()
}

test('FR-1, FR-536: see yourself, then sign out: the api session ends and the browser goes to the end-session URL', async ({
  page,
  context,
}) => {
  const name = 'E2E User'
  const { email } = await registerViaApi(context, 'auth', name)
  await page.goto('/home')
  await expect(page.getByRole('heading', { level: 1, name: 'Welcome, E2E', exact: true })).toBeVisible()

  // GET /api/auth/me returns the new user (cookie session).
  const me = await page.request.get('/api/auth/me')
  expect(me.status()).toBe(200)
  expect(await me.json()).toMatchObject({ email, name })

  // Account page shows the profile.
  await openUserMenu(page)
  await page.getByRole('menuitem', { name: 'Account' }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Account', exact: true })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Profile' }).getByText(email)).toBeVisible()

  // FR-536: Sign out → 200 { endSessionUrl }, and the browser navigates to it (the auth host's /connect/endsession).
  await openUserMenu(page)
  const loggedOut = page.waitForResponse((r) => r.url().endsWith('/api/auth/logout') && r.request().method() === 'POST')
  const endSession = page.waitForRequest((r) => new URL(r.url()).pathname === '/connect/endsession')
  await page.getByRole('menuitem', { name: 'Sign out' }).click()
  expect((await loggedOut).status()).toBe(200)
  // The logout body is gone once the page navigates, so check the end-session request the browser made instead.
  const endSessionUrl = new URL((await endSession).url())
  expect(endSessionUrl.searchParams.get('client_id')).toBe('tevrin-web')
  expect(endSessionUrl.searchParams.get('post_logout_redirect_uri')).toMatch(/^http:\/\/localhost:3000\/?$/)
  expect((await page.request.get('/api/auth/me')).status()).toBe(401)
})

// M110: real flow through auth: register on /account/register, sign in (and a wrong password) on /account/signin, come
// back to the returnUrl, and sign out ending both sessions.
test.fixme('FR-1: register, sign out and sign back in through the auth host pages', () => {
  // M110 adds this spec, with axe on /account/signin and /account/register.
})

test('FR-4: create a token (shown once) and revoke it', async ({ page, context }) => {
  await registerViaApi(context, 'tok', 'Token User')
  await page.goto('/account')
  await expect(page.getByRole('heading', { level: 1, name: 'Account', exact: true })).toBeVisible()

  await page.getByLabel('Name', { exact: true }).fill('E2E token')
  await page.getByRole('button', { name: 'Create token' }).click()
  await expect(page.getByLabel('Your new token')).toHaveValue(/^tevrin_pat_/)
  await page.getByRole('button', { name: 'Done' }).click()
  await expect(page.getByLabel('Your new token')).toHaveCount(0)

  await page.getByRole('button', { name: 'Revoke E2E token' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Revoke token' }).click()
  await expect(page.getByRole('list', { name: 'API tokens' }).getByText('Revoked')).toBeVisible()
})
