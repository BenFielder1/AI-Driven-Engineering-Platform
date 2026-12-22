import { expect, test } from '@playwright/test'

import { projectState, registerViaApi } from './support/api.ts'
import { AGENT_TIMEOUT, createVercelConnection, currentPhase } from './support/lifecycle.ts'

/**
 * FR-641–FR-645 on the E2E deployment (Fake LLM, Local Git): the wizard's default asks for a recommendation, the project
 * opens on Analysis, the Fake Stack Advisor recommends Next.js with Prisma on Vercel and Supabase (FakeStackAdvisorResponder),
 * the Owner adds the missing Vercel connection and comes back, approves without Supabase, and continues to Refinement.
 */
test('FR-641, FR-642, FR-643, FR-644: a new project gets a recommended stack, a connection is added on the way, and refinement starts once it is approved', async ({
  page,
}) => {
  test.setTimeout(5 * 60_000)
  const context = page.context()
  await registerViaApi(context, 'recommend', 'Recommend Owner')
  const name = `E2E Recommend ${String(Date.now())}`
  const next = page.getByRole('button', { name: 'Next', exact: true })

  await page.goto('/build/new')
  await expect(page.getByRole('heading', { name: 'Step 1 of 8: Source' })).toBeVisible()
  await next.click()
  await page.getByLabel('Project name').fill(name)
  await page.getByLabel('Your idea').fill('A booking site for a small climbing gym.')
  await next.click()
  await expect(page.getByRole('heading', { name: 'Step 3 of 8: Repository' })).toBeVisible()
  await page.getByRole('radio', { name: /^Local repository/ }).check()
  await next.click()
  await expect(page.getByRole('heading', { name: 'Step 4 of 8: Version' })).toBeVisible()
  await next.click()
  await expect(page.getByRole('radio', { name: /^Recommend a stack/ })).toBeChecked()
  await expect(page.getByRole('radio', { name: /^No stack/ })).toHaveCount(0)
  await next.click()
  await expect(page.getByRole('heading', { name: 'Step 6 of 8: Configuration' })).toBeVisible()
  await next.click()
  await expect(page.getByRole('heading', { name: 'Step 8 of 8: Review & create' })).toBeVisible()
  await page.getByRole('button', { name: 'Create build project' }).click()

  // FR-641: the project opens on Analysis; FR-644: the recommendation arrives live.
  await expect(page).toHaveURL(/\/build\/[^/]+\/analysis$/)
  const projectId = /\/build\/([^/?#]+)/.exec(page.url())?.[1] ?? ''
  expect(await projectState(context, projectId)).toMatchObject({ phase: 'analysis' })
  const layers = page.getByRole('list', { name: 'Stack layers' })
  await expect(layers).toBeVisible({ timeout: AGENT_TIMEOUT })
  await expect(page.getByTestId('recommended-frontend')).toContainText('Next.js')
  const host = page.getByTestId('recommended-frontendHost')
  await expect(host).toContainText('Needs a connection')

  // §7: usable at 360 px: no sideways scroll, and the actions stay inside the screen.
  const viewport = page.viewportSize() ?? { width: 1280, height: 720 }
  await page.setViewportSize({ width: 360, height: 800 })
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
  expect(overflow).toBeLessThanOrEqual(0)
  for (const control of [host.getByRole('link', { name: /^Connect Vercel/ }), page.getByRole('button', { name: 'Approve', exact: true })]) {
    await control.scrollIntoViewIfNeeded()
    await expect(control).toBeInViewport({ ratio: 1 })
  }
  await page.setViewportSize(viewport)

  // FR-643: add the connection on Connections, then back to the same place.
  await host.getByRole('link', { name: /^Connect Vercel/ }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Connections' })).toBeVisible()
  await createVercelConnection(context)
  await page.getByRole('link', { name: 'Back to the stack recommendation' }).click()
  await expect(host.getByText('Connected', { exact: true })).toBeVisible()
  await expect(page.getByTestId('recommended-databaseHost')).toContainText('Needs a connection')

  // A missing connection never blocks the approval.
  await page.getByRole('button', { name: 'Approve', exact: true }).click()
  await page.getByRole('dialog', { name: /^Approve stack profile v\d+\?$/ }).getByRole('button', { name: /^Approve/ }).click()
  await page.getByRole('button', { name: 'Continue to Refinement' }).click()
  await expect(page).toHaveURL(new RegExp(`/build/${projectId}/refinement$`))
  await expect(currentPhase(page)).toContainText('Refinement')
})
