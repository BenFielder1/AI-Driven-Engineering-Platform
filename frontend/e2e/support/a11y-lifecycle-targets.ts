import { expect, type Locator, type Page } from '@playwright/test'

import { showParallelSteps } from './parallel-steps.ts'
import type { A11yFixture } from './a11y-fixture.ts'

/** A page (in a state) scanned by axe in both themes and checked at 375 px (a11y.spec.ts). */
export interface A11yTarget {
  name: string
  path: () => string
  signedIn: boolean
  /** Visible once the page has loaded its data. */
  ready: (page: Page) => Locator
  prepare?: (page: Page) => Promise<void>
}

const STAGES = ['Refinement', 'Specification', 'Planning', 'Execution', 'Review', 'Release'] as const

const WIZARD_STEPS = ['Source', 'Project idea', 'Repository', 'Version', 'Stack', 'Configuration', 'Deployment', 'Review & create'] as const

export const stepHeading = (page: Page, n: number) =>
  page.getByRole('heading', { name: `Step ${String(n)} of 8: ${WIZARD_STEPS[n - 1] ?? ''}` })

/**
 * FR-5, FR-66, FR-74, FR-88 (§7.2): walks the eight-step wizard from scratch up to `step`, with valid input on every
 * step before it (Local repository, Recommend a stack). Step 7 is a composed stack's only (the composed-stack targets cover it).
 */
export async function wizardTo(page: Page, step: number) {
  for (let n = 1; n < step; n++) {
    await expect(stepHeading(page, n)).toBeVisible()
    if (n === 2) {
      await page.getByLabel('Project name').fill('A11y wizard')
      await page.getByLabel('Your idea').fill('Checking every wizard step for accessibility.')
    } else if (n === 3) {
      await page.getByRole('radio', { name: /^Local repository/ }).check()
    }
    await page.getByRole('button', { name: 'Next' }).click()
    if (n === 6) {
      // FR-641: Recommend a stack, the default, skips the Deployment step.
      n = 7
    }
  }
  await expect(stepHeading(page, step)).toBeVisible()
}

/** Clicks every "show more" toggle in `scope` that is still collapsed (the label of a toggled one changes). */
async function expandAll(toggles: Locator) {
  for (let guard = 0; guard < 20 && (await toggles.count()) > 0; guard++) {
    await toggles.first().click()
  }
  await expect(toggles).toHaveCount(0)
}

/**
 * NFR-A11Y2 (§8): the 0.2.0 pages — every wizard step but Deployment, the six stage pages of a released project, artifacts, Execution
 * runs with an attempt history open, Review with the charts' table alternatives, deployments, deployment settings and
 * connections.
 */
export function lifecycleTargets(fixture: () => A11yFixture): A11yTarget[] {
  const project = (path: string) => () => `/build/${fixture().projectId}${path}`
  return [
    ...WIZARD_STEPS.map((title, i) => ({ title, i })).filter(({ title }) => title !== 'Deployment').map(
      ({ title, i }): A11yTarget => ({
        name: `wizard step ${String(i + 1)} of 8 (${title})`,
        path: () => '/build/new',
        signedIn: true,
        ready: (p) => stepHeading(p, 1),
        prepare: (p) => wizardTo(p, i + 1),
      }),
    ),
    ...STAGES.map(
      (stage): A11yTarget => ({
        name: `stage page ${stage}`,
        path: project(`/${stage.toLowerCase()}`),
        signedIn: true,
        // The Release page also has a "Release" panel heading; the stage title comes first.
        ready: (p) => p.getByRole('heading', { level: 2, name: stage, exact: true }).first(),
      }),
    ),
    {
      name: 'artifacts',
      path: project('/artifacts'),
      signedIn: true,
      ready: (p) => p.getByRole('list', { name: 'Artifact types' }),
    },
    {
      name: 'execution runs expanded with attempt history',
      path: project('/execution'),
      signedIn: true,
      ready: (p) => p.getByRole('list', { name: 'Runs' }),
      prepare: async (p) => {
        await expandAll(p.getByRole('list', { name: 'Runs' }).getByRole('button', { expanded: false, name: /·/ }))
        await p.getByRole('button', { name: /^Show attempt history/ }).first().click()
        await expect(p.getByRole('list', { name: /^Attempts of step/ }).first()).toBeVisible()
      },
    },
    {
      // FR-638: two steps running and one that waits, with their usage and plan fields.
      name: 'execution with parallel steps',
      path: project('/execution'),
      signedIn: true,
      ready: (p) => p.getByRole('list', { name: 'Execution steps' }),
      prepare: async (p) => {
        await showParallelSteps(p)
        await p.reload()
        await expect(p.getByRole('list', { name: 'Running steps' })).toBeVisible()
        await p.getByText(/^Task and declared files/).first().click()
        await expect(p.getByText('Spec sections').first()).toBeVisible()
      },
    },
    {
      name: 'settings (execution)',
      path: project('/settings/execution'),
      signedIn: true,
      ready: (p) => p.getByLabel('Steps at the same time'),
    },
    {
      name: 'review with the charts as tables',
      path: project('/review'),
      signedIn: true,
      ready: (p) => p.getByRole('heading', { name: /^Latest report: cycle/ }),
      prepare: async (p) => {
        // §8: charts have table alternatives.
        const toTable = p.getByRole('button', { name: 'View as table' })
        await expect(toTable.first()).toBeVisible()
        const charts = await toTable.count()
        await expandAll(toTable)
        await expect(p.getByRole('button', { name: 'View as chart' })).toHaveCount(charts)
        await expect(p.getByRole('region', { name: /table$/ })).toHaveCount(charts)
      },
    },
    {
      name: 'deployments',
      path: project('/deployments'),
      signedIn: true,
      ready: (p) => p.getByRole('heading', { level: 2, name: 'Deployments', exact: true }),
    },
    {
      name: 'settings (deployment)',
      path: project('/settings/deployment'),
      signedIn: true,
      ready: (p) => p.getByRole('heading', { level: 2, name: 'Deployment', exact: true }),
    },
    {
      name: 'connections',
      // FR-586: /connections redirects here.
      path: () => '/settings/connections',
      signedIn: true,
      ready: (p) => p.getByRole('heading', { level: 1, name: 'Connections', exact: true }),
    },
  ]
}
