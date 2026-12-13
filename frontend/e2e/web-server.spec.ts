// FR-197: copy that names the product says Tevrin (it said AIDE before 0.6.0); the assertions below use the new copy.
import { expect, test, type Page, type WebSocket } from '@playwright/test'

import { createProjectViaApi, registerViaApi, signInViaSeam } from './support/api.ts'

/**
 * 0.3.0 web server checks in a real browser (runs in CI's core shard: every spec not named as a flows or a11y spec):
 * - FR-98: on a project page, SignalR's projects hub runs over a WebSocket through the same-origin /api proxy
 * - FR-99: the security headers and the per-request CSP nonce on /login (with ?error=, so it stays: FR-538), and no CSP
 *   violations during a smoke flow
 * - FR-95: an unknown path renders the 0.2.0 not-found page with HTTP 404
 * - FR-101: the theme class is on <html> before hydration (the inline theme-init script, no light flash), and a smoke
 *   flow requests nothing from a third-party origin (fonts are self-hosted)
 * Test-only observation goes through Playwright (WebSocket events, init scripts); the app has no test hooks.
 */

/** FR-538: /login with an error shows it and Try again instead of going on to the sign-in start. */
const LOGIN_STAYS = '/login?error=SIGN_IN_FAILED'

declare global {
  interface Window {
    __cspViolations?: string[]
  }
}

/** Records CSP violations (the DOM event and console reports) for the page's whole life, across navigations. */
async function watchCsp(page: Page): Promise<() => Promise<string[]>> {
  const reported: string[] = []
  page.on('console', (message) => {
    if (/content[- ]security[- ]policy/i.test(message.text())) {
      reported.push(message.text())
    }
  })
  await page.addInitScript(() => {
    window.__cspViolations = []
    document.addEventListener('securitypolicyviolation', (e) => {
      window.__cspViolations?.push(`${e.violatedDirective} ${e.blockedURI}`)
    })
  })
  return async () => [...reported, ...(await page.evaluate(() => window.__cspViolations ?? []))]
}

test('FR-99: /login has the security headers and a fresh CSP nonce that every inline script carries', async ({ page }) => {
  // FR-538: /login?error= stays on the page (plain /login goes straight on to the sign-in start).
  const first = await page.goto(LOGIN_STAYS)
  expect(first?.status()).toBe(200)
  const headers = first?.headers() ?? {}
  const csp = headers['content-security-policy'] ?? ''
  expect(csp).toContain("default-src 'self'")
  expect(csp).toContain("connect-src 'self'")
  expect(csp).toMatch(/script-src 'self' 'nonce-[A-Za-z0-9+/=]+' 'strict-dynamic'/)
  expect(csp).toContain("object-src 'none'")
  expect(csp).toContain("base-uri 'self'")
  expect(csp).toContain("frame-ancestors 'none'")
  expect(headers['x-content-type-options']).toBe('nosniff')
  expect(headers['referrer-policy']).toBe('strict-origin-when-cross-origin')
  expect(headers['x-frame-options']).toBe('DENY')
  expect(headers['cache-control']).toMatch(/no-cache|no-store/)

  const nonce = /'nonce-([^']+)'/.exec(csp)?.[1]
  expect(nonce).toBeTruthy()
  // Browsers hide the nonce attribute from the DOM; the `nonce` property keeps it.
  const inlineNonces = await page.evaluate(() =>
    [...document.querySelectorAll('script')].filter((s) => !s.src).map((s) => s.nonce),
  )
  expect(inlineNonces.length).toBeGreaterThan(0)
  expect(new Set(inlineNonces)).toEqual(new Set([nonce]))

  const second = await page.goto(LOGIN_STAYS)
  expect(second?.headers()['content-security-policy']).not.toContain(`'nonce-${nonce ?? ''}'`)

  const api = await page.request.get('/api/health/ready')
  expect(api.headers()['x-content-type-options']).toBe('nosniff')
})

test('FR-98, FR-99: a project page runs live updates over a WebSocket through /api, with no CSP violations', async ({ page, context }) => {
  const violations = await watchCsp(page)
  const sockets: WebSocket[] = []
  const joinedOverSocket = new Promise<void>((resolve) => {
    page.on('websocket', (ws) => {
      sockets.push(ws)
      ws.on('framesent', (frame) => {
        if (typeof frame.payload === 'string' && frame.payload.includes('"target":"Join"')) {
          resolve()
        }
      })
    })
  })

  // Smoke flow: signed out → marketing Home (FR-211; no CSP violations there either), then signed in → projects → a project.
  // FR-546: the Home h1 is the §7.1 headline.
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1, name: /^AI workflows you can watch, approve and ship\./ })).toBeVisible()
  await registerViaApi(context, 'v3web')
  const project = await createProjectViaApi(context, `Web server ${String(Date.now())}`)
  await page.goto('/build')
  await expect(page.getByRole('heading', { level: 1, name: 'Build projects', exact: true })).toBeVisible()
  await page.goto(`/build/${project.id}`)

  await expect(page.getByTestId('live-indicator')).toHaveAttribute('data-status', 'live', { timeout: 20_000 })
  await joinedOverSocket
  const hub = sockets.filter((ws) => new URL(ws.url()).pathname === '/api/hubs/projects')
  expect(hub.length).toBeGreaterThan(0)
  const origin = new URL(page.url()).host
  for (const ws of hub) {
    expect(new URL(ws.url()).host).toBe(origin)
  }
  expect(hub.some((ws) => !ws.isClosed())).toBe(true)

  expect(await violations()).toEqual([])
})

for (const scheme of ['dark', 'light'] as const) {
  test(`FR-101: with system ${scheme} mode and empty storage, <html> is ${scheme} before hydration`, async ({ browser }) => {
    const context = await browser.newContext({ colorScheme: scheme })
    const page = await context.newPage()
    // No app JavaScript at all: only the inline theme-init script in <head> can set the class.
    await page.route('**/_next/static/**/*.js', (route) => route.abort())
    await page.goto(LOGIN_STAYS, { waitUntil: 'domcontentloaded' })
    const html = await page.evaluate(() => ({
      className: document.documentElement.className,
      colorScheme: document.documentElement.style.colorScheme,
    }))
    expect(html.className.split(/\s+/)).toContain(scheme)
    expect(html.className.split(/\s+/)).not.toContain(scheme === 'dark' ? 'light' : 'dark')
    expect(html.colorScheme).toBe(scheme)
    await context.close()
  })
}

test('FR-95: an unknown path renders the 0.2.0 not-found page with HTTP 404', async ({ page }) => {
  const res = await page.goto('/this-route-does-not-exist')
  expect(res?.status()).toBe(404)
  await expect(page.getByRole('heading', { level: 1, name: 'Page not found', exact: true })).toBeVisible()
})

test('FR528_redirect: /projects… answers 308 to /build… with the query kept; /projectsx and /api/projects are untouched (§4.124)', async ({ request }) => {
  for (const [from, to] of [
    ['/projects', '/build'],
    ['/projects/new?source=import', '/build/new?source=import'],
    ['/projects/abc/artifacts?tab=history', '/build/abc/artifacts?tab=history'],
    ['/projects/0193b2/artifacts/spec?version=3', '/build/0193b2/artifacts/spec?version=3'],
  ] as const) {
    const res = await request.get(from, { maxRedirects: 0 })
    expect(res.status(), from).toBe(308)
    expect(res.headers().location, from).toBe(to)
  }
  expect((await request.get('/projectsx', { maxRedirects: 0 })).status()).toBe(404)
  expect((await request.get('/api/projects', { maxRedirects: 0 })).status()).not.toBe(308)
})

test('FR528_redirect: a bookmarked /projects/{id} page opens the build project at /build/{id}', async ({ page, context }) => {
  await registerViaApi(context, 'v1redirect')
  const project = await createProjectViaApi(context, `Redirect ${String(Date.now())}`)

  await page.goto(`/projects/${project.id}?from=bookmark`)

  await expect(page).toHaveURL(new RegExp(`/build/${project.id}(\\?|$)`))
  await expect(page.getByRole('heading', { level: 1, name: project.name })).toBeVisible()
})

test('FR-101: a smoke flow (sign in → home → a project) requests nothing from a third-party origin', async ({ browser, page, context }) => {
  // The user and project are set up in a separate context; this page's context then signs in through the testing seam
  // (FR-539: the sign-in pages are on the auth host, a separate origin by design; M110 covers that flow).
  const setup = await browser.newContext()
  const user = await registerViaApi(setup, 'v3origin')
  const project = await createProjectViaApi(setup, `Web origin ${String(Date.now())}`)
  await setup.close()

  const requested: string[] = []
  page.on('request', (request) => {
    requested.push(request.url())
  })

  await page.goto(LOGIN_STAYS)
  await expect(page.getByRole('heading', { level: 1, name: 'Sign in to Tevrin', exact: true })).toBeVisible()
  const appOrigin = new URL(page.url()).origin
  await signInViaSeam(context, user.email)
  await page.goto('/home')
  await expect(page.getByRole('heading', { level: 1, name: /^Welcome, / })).toBeVisible()
  await expect(page).toHaveURL(/\/home$/)
  await page.goto(`/build/${project.id}`)
  await expect(page.getByRole('heading', { level: 1, name: project.name })).toBeVisible()
  // Let the page's own requests (API calls, lazy chunks, hub negotiate) finish. WebSocket frames don't count as
  // requests here; FR-98's test covers the hub connection.
  await page.waitForLoadState('networkidle')

  const network = requested.filter((url) => !url.startsWith('data:') && !url.startsWith('blob:'))
  expect(network.length).toBeGreaterThan(0)
  expect(network.filter((url) => new URL(url).origin !== appOrigin)).toEqual([])
})
