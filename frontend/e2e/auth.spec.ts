// FR-197: copy that names the product says Tevrin (it said AIDE before 0.6.0); the assertions below use the new copy.
import { AxeBuilder } from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

import { password, registerViaApi, uniqueEmail } from './support/api.ts'

// FR-1, FR-536 end to end against a real API. Most users are made through the testing sign-in seam (FR-539); the
// FR-539 spec below registers, signs out and signs in through the auth host's pages.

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
  baseURL,
}) => {
  const name = 'E2E User'
  const { email } = await registerViaApi(context, 'auth', name)
  await page.goto('/home')
  await expect(page.getByRole('heading', { level: 1, name: 'Welcome, E2E', exact: true })).toBeVisible()

  // GET /api/auth/me returns the new user (cookie session).
  const me = await page.request.get('/api/auth/me')
  expect(me.status()).toBe(200)
  expect(await me.json()).toMatchObject({ email, name })

  // FR-586: Settings → Profile shows the email.
  await openUserMenu(page)
  await page.getByRole('menuitem', { name: 'Settings' }).click()
  await expect(page).toHaveURL(/\/settings\/profile$/)
  await expect(page.getByRole('heading', { level: 1, name: 'Profile', exact: true })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Email' }).getByText(email)).toBeVisible()

  // FR-536: Sign out → 200 { endSessionUrl }, and the browser navigates to it (the auth host's /connect/endsession).
  await openUserMenu(page)
  const loggedOut = page.waitForResponse((r) => r.url().endsWith('/api/auth/logout') && r.request().method() === 'POST')
  const endSession = page.waitForRequest((r) => new URL(r.url()).pathname === '/connect/endsession')
  await page.getByRole('menuitem', { name: 'Sign out' }).click()
  expect((await loggedOut).status()).toBe(200)
  // The logout body is gone once the page navigates, so check the end-session request the browser made instead.
  const endSessionUrl = new URL((await endSession).url())
  expect(endSessionUrl.searchParams.get('client_id')).toBe('tevrin-web')
  // The web origin under test (CI's :3000, or :8080 for deploy-local.sh --e2e), with its trailing slash.
  expect(new URL(endSessionUrl.searchParams.get('post_logout_redirect_uri') ?? '').href).toBe(new URL('/', baseURL).href)
  expect((await page.request.get('/api/auth/me')).status()).toBe(401)
})

// FR-539 (M110): the real flow through the auth host's pages (FR-532, FR-535, FR-536, FR-538). The web app's /register and
// /login only redirect; the forms live on `auth` (http://localhost:5081 in the dev loop and CI), so the pages are found by
// their path and the auth origin is read from the URL the browser lands on.
const WCAG_TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']

function onAuthPage(path: '/account/signin' | '/account/register', baseURL: string | undefined) {
  const web = new URL(baseURL ?? 'http://localhost:3000').origin
  return (url: URL) => url.origin !== web && url.pathname === path
}

function onWebPage(path: string, baseURL: string | undefined) {
  const web = new URL(baseURL ?? 'http://localhost:3000').origin
  return (url: URL) => url.origin === web && url.pathname === path
}

test('FR-539, FR-1: register, sign out and sign back in through the auth host pages', async ({ page, baseURL }) => {
  const email = uniqueEmail('idp')
  const name = 'Idp Person'

  // /register → /api/auth/signin?prompt=create → auth's /connect/authorize → Create an account.
  await page.goto('/register')
  await page.waitForURL(onAuthPage('/account/register', baseURL))
  await expect(page.getByRole('heading', { level: 1, name: 'Create your Tevrin account' })).toBeVisible()
  await page.getByLabel('Email', { exact: true }).fill(email)
  await page.getByLabel('Name', { exact: true }).fill(name)
  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Create account' }).click()

  // The code flow comes back to the web app's callback, which sets tevrin.auth and returns to /home.
  await page.waitForURL(onWebPage('/home', baseURL))
  await expect(page.getByRole('heading', { level: 1, name: 'Welcome, Idp', exact: true })).toBeVisible()
  const me = await page.request.get('/api/auth/me')
  expect(me.status()).toBe(200)
  expect(await me.json()).toMatchObject({ email, name })

  // FR-536: sign out ends both sessions and lands on the marketing home page.
  await openUserMenu(page)
  await page.getByRole('menuitem', { name: 'Sign out' }).click()
  await page.waitForURL(onWebPage('/', baseURL))
  expect((await page.request.get('/api/auth/me')).status()).toBe(401)

  // With tevrin.idp gone too, opening /home shows the Sign in form on auth.
  await page.goto('/home')
  await page.waitForURL(onAuthPage('/account/signin', baseURL))
  await expect(page.getByRole('heading', { level: 1, name: 'Sign in to Tevrin' })).toBeVisible()

  // §7.2: a wrong password stays on the form with the generic message.
  await page.getByLabel('Email', { exact: true }).fill(email)
  await page.getByLabel('Password', { exact: true }).fill('not-the-password1')
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await expect(page.getByText('Email or password is incorrect.')).toBeVisible()
  expect(onAuthPage('/account/signin', baseURL)(new URL(page.url()))).toBe(true)

  await page.getByLabel('Password', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.waitForURL(onWebPage('/home', baseURL))
  await expect(page.getByRole('heading', { level: 1, name: 'Welcome, Idp', exact: true })).toBeVisible()
  expect(await (await page.request.get('/api/auth/me')).json()).toMatchObject({ email })
})

test("FR-539, FR-532: the auth host's Sign in and Create an account pages pass axe (WCAG 2.2 AA), light and dark", async ({
  page,
  baseURL,
  browserName,
}, testInfo) => {
  test.skip(browserName !== 'chromium', 'axe results are engine-neutral; a11y scans run on Chromium only')
  await page.goto('/register')
  await page.waitForURL(onAuthPage('/account/register', baseURL))
  const registerUrl = page.url()
  await page.getByRole('link', { name: 'Sign in', exact: true }).click()
  await page.waitForURL(onAuthPage('/account/signin', baseURL))
  const signInUrl = page.url()

  for (const [label, url] of [
    ['/account/signin', signInUrl],
    ['/account/register', registerUrl],
  ] as const) {
    for (const colorScheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme })
      await page.goto(url)
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze()
      const violations = results.violations.map((v) => ({
        id: v.id,
        impact: v.impact,
        help: v.help,
        nodes: v.nodes.map((n) => ({ target: n.target.join(' '), summary: n.failureSummary })),
      }))
      await testInfo.attach(`axe-${label.replaceAll('/', '-')}-${colorScheme}.json`, {
        body: JSON.stringify({ page: label, colorScheme, violations }, null, 2),
        contentType: 'application/json',
      })
      expect(violations, `${label} (${colorScheme}): ${JSON.stringify(violations, null, 2)}`).toEqual([])
    }
  }
})

test('FR-4: create a token (shown once) and revoke it', async ({ page, context }) => {
  await registerViaApi(context, 'tok', 'Token User')
  await page.goto('/settings/tokens')
  await expect(page.getByRole('heading', { level: 1, name: 'API tokens', exact: true })).toBeVisible()

  await page.getByLabel('Name', { exact: true }).fill('E2E token')
  await page.getByRole('button', { name: 'Create token' }).click()
  await expect(page.getByLabel('Your new token')).toHaveValue(/^tevrin_pat_/)
  await page.getByRole('button', { name: 'Done' }).click()
  await expect(page.getByLabel('Your new token')).toHaveCount(0)

  await page.getByRole('button', { name: 'Revoke E2E token' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Revoke token' }).click()
  await expect(page.getByRole('list', { name: 'API tokens' }).getByText('Revoked')).toBeVisible()
})
