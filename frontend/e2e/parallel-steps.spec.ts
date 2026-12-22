import { expect, test } from '@playwright/test'

import { apiJson, driveProject, registerViaApi } from './support/api.ts'
import { createLocalProject } from './support/lifecycle.ts'
import { showParallelSteps } from './support/parallel-steps.ts'

/** FR-635, FR-636, FR-638 (1.1.0): the parallel steps setting, the plan warning and the Execution page. */

test('FR636_setting_saves: the Owner sets three steps at the same time and it survives a reload', async ({ page, context }) => {
  await registerViaApi(context, 'parallel-setting')
  const { id } = await createLocalProject(context, { name: `E2E Parallel setting ${String(Date.now())}` })

  await page.goto(`/build/${id}/settings/execution`)
  const field = page.getByLabel('Steps at the same time')
  await expect(field).toHaveValue('1')
  await field.fill('3')
  await page.getByRole('button', { name: 'Save changes' }).click()
  await expect(page.getByText('Settings saved.', { exact: true })).toBeVisible()

  const project = await apiJson<{ maxParallelSteps: number; maxStepToolCalls: number }>(context, 'GET', `/api/projects/${id}`)
  expect(project).toMatchObject({ maxParallelSteps: 3, maxStepToolCalls: 80 })
  await page.reload()
  await expect(field).toHaveValue('3')
})

test('FR635_FR638: a plan without the fields warns, and the Execution page shows every running step and what the next one waits for', async ({
  page,
  context,
}) => {
  test.setTimeout(6 * 60_000)
  await registerViaApi(context, 'parallel-steps')
  const { id } = await createLocalProject(context, { name: `E2E Parallel steps ${String(Date.now())}` })
  await driveProject(context, id, 'planning')

  // The Fake planner's plans don't have the fields.
  await page.goto(`/build/${id}/planning`)
  await expect(page.getByText('Steps will run one at a time', { exact: true })).toBeVisible()

  const plan = await apiJson<{ id: string }>(context, 'GET', `/api/projects/${id}/artifacts/implementation_plan/latest`)
  await apiJson(context, 'POST', `/api/projects/${id}/artifacts/${plan.id}/approve`, {})
  await showParallelSteps(page)
  await page.goto(`/build/${id}/execution`)

  const running = page.getByRole('list', { name: 'Running steps' })
  await expect(running.getByRole('listitem')).toHaveCount(2)
  const steps = page.getByRole('list', { name: 'Execution steps' })
  await expect(steps.getByText('(running now)')).toHaveCount(2)
  await expect(steps.getByText('Waiting: shares App.tsx with step 2.')).toBeVisible()
  await expect(steps.getByText('76.9%').first()).toBeVisible()

  // By keyboard: the link opens the collapsed run and goes to the step's details.
  await page.getByRole('list', { name: 'Runs', exact: true }).getByRole('button', { name: /^Implementation plan v1/ }).press('Enter')
  await expect(steps).toHaveCount(0)
  await running.getByRole('link', { name: 'Step 2: Parallel step 2', exact: true }).press('Enter')
  const second = steps.getByRole('listitem', { name: 'Step 2: Parallel step 2', exact: true })
  await expect(second).toBeFocused()
  await expect(second).toBeInViewport()
})
