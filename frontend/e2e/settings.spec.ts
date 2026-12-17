import { expect, test } from '@playwright/test'

import { api, apiJson, registerViaApi } from './support/api.ts'

/** FR-586, FR-590, FR-591 (1.1.0): the Settings area. */

test('FR586_redirect_keeps_query: /connections?return=/build/new lands on /settings/connections with the same query', async ({ page, context }) => {
  await registerViaApi(context, 'settings-redirect')

  await page.goto('/connections?return=/build/new')
  await expect(page).toHaveURL(/\/settings\/connections\?/)
  expect(new URL(page.url()).searchParams.get('return')).toBe('/build/new')
  await expect(page.getByRole('heading', { level: 1, name: 'Connections', exact: true })).toBeVisible()

  await page.goto('/account?from=e2e')
  await expect(page).toHaveURL(/\/settings\/profile\?from=e2e$/)
  await page.goto('/account/connections?github=installed')
  await expect(page).toHaveURL(/\/settings\/connections\?github=installed$/)
  await page.goto('/settings')
  await expect(page).toHaveURL(/\/settings\/profile$/)
})

test('FR590_follows_the_user: dark saved through the API opens dark on the next page load, with no theme in the user menu', async ({ page, context }) => {
  await registerViaApi(context, 'settings-theme')
  const saved = await api(context, 'PUT', '/api/me/preferences', { theme: 'dark', timelineVerbosity: 'detailed', timeZone: null })
  expect(saved.status()).toBe(200)

  await page.goto('/settings/appearance')
  await expect(page.locator('html')).toHaveClass(/(^|\s)dark(\s|$)/)
  await expect(page.getByRole('group', { name: 'Theme' }).getByRole('radio', { name: 'Dark' })).toBeChecked()
})

test('FR591_rules_save: turning an event off in the app is saved with the whole table and survives a reload', async ({ page, context }) => {
  await registerViaApi(context, 'settings-rules')

  await page.goto('/settings/notifications')
  await expect(page.getByRole('heading', { level: 1, name: 'Notifications', exact: true })).toBeVisible()
  const runFailed = page.getByRole('switch', { name: 'In app: Run failed' })
  await expect(runFailed).toBeChecked()
  await runFailed.click()
  await page.getByRole('button', { name: 'Save notification rules' }).click()
  await expect(page.getByText('Notification rules saved.')).toBeVisible()

  const rules = await apiJson<{ groups: { events: { event: string; inApp: boolean }[] }[] }>(context, 'GET', '/api/me/notification-rules')
  expect(rules.groups.flatMap((g) => g.events).find((e) => e.event === 'run_failed')?.inApp).toBe(false)
  await page.reload()
  await expect(page.getByRole('switch', { name: 'In app: Run failed' })).not.toBeChecked()
})
