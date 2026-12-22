import type { Page, Route } from '@playwright/test'

import type { components } from '../../src/api/generated/schema.ts'

type Steps = components['schemas']['ExecutionStepsDto']
type Step = components['schemas']['ExecutionStepDto']
type Runs = components['schemas']['ExecutionRunDto'][]

const usage: components['schemas']['AgentRunUsageDto'] = {
  inputTokens: 520_000,
  uncachedInputTokens: 20_000,
  cachedInputTokens: 400_000,
  cacheWriteTokens: 100_000,
  outputTokens: 5_000,
  cost: null,
  cachedShare: 0.7692,
}

/** Steps 1 and 2 run (2 again, as its change didn't fit) and step 3 waits for step 2. */
const states: Partial<Step>[] = [
  { status: 'in_progress', waits: null, joinFailures: 0 },
  { status: 'in_progress', waits: null, joinFailures: 1 },
  { status: 'pending', attempt: 0, startedAt: null, waits: { kind: 'clash', steps: [2], reason: 'shares App.tsx with step 2' } },
]

/**
 * FR-638: the page as it is with two steps running and one held back. The Fake provider's steps end too fast to catch that
 * moment, so the project's real responses are changed on their way to the page. Call it before the page loads (or reload).
 */
export async function showParallelSteps(page: Page) {
  const threeOf = <T extends { id: string }>(first: T) =>
    states.map((state, i) => ({ ...first, ...state, id: `${first.id.slice(0, -1)}${String(i)}`, number: i + 1, title: `Parallel step ${String(i + 1)}` }))
  // The page refetches by itself, so a request can still be open when the test closes the page.
  const whileOpen = (handle: (route: Route) => Promise<void>) => async (route: Route) => {
    try {
      await handle(route)
    } catch (error) {
      if (!page.isClosed()) {
        throw error
      }
    }
  }
  await page.route(/\/api\/projects\/[^/]+\/execution\/steps(\?|$)/, whileOpen(async (route) => {
    const response = await route.fetch()
    const body = (await response.json()) as Steps
    const [first] = body.steps
    if (!first) {
      throw new Error('The project has no execution steps')
    }
    const step: Step = { ...first, completedAt: null, commitSha: null, commitUrl: null, fileManifest: null, dependencies: [], sections: ['5. Data'], read: [], shared: null }
    await route.fulfill({ response, json: { ...body, steps: threeOf(step), currentStepNumber: 1, runningStepNumbers: [1, 2] } satisfies Steps })
  }))
  await page.route(/\/api\/projects\/[^/]+\/execution\/runs(\?|$)/, whileOpen(async (route) => {
    const response = await route.fetch()
    const body = (await response.json()) as Runs
    const json = body.map((run) => {
      const [first] = run.steps
      return first ? { ...run, steps: threeOf({ ...first, commitSha: null, commitUrl: null, usage, toolCallCount: 95 }) } : run
    })
    await route.fulfill({ response, json })
  }))
}
