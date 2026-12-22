import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { delay, http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { seedExecution, seedStepAttempts, syncExecutionState } from '../../mocks/handlers/execution'
import type { StoredExecutionStep, StoredProject } from '../../mocks/handlers/projects'
import { mockUsage, workedExampleUsage } from '../../mocks/handlers/usage'
import { server } from '../../mocks/server'
import { seedProjectAs } from '../../test/artifacts'
import { projectEvent } from '../../test/fake-live'
import { requestsTo } from '../../test/project-settings'
import { renderRoute } from '../../test/render'
import type { StepWait } from './execution-api'

const done = { status: 'completed', attempt: 1 } as const
const running = { status: 'in_progress', attempt: 1, startedAt: '2026-09-01T10:00:00Z' } as const

/** Steps 1..n with `states[i]` applied to step i + 1. */
function seed(states: Partial<StoredExecutionStep>[], setup?: (p: StoredProject) => void) {
  return seedProjectAs('contributor', (p) => {
    seedExecution(p, states.length, (steps) => {
      states.forEach((state, i) => Object.assign(steps[i] ?? {}, state))
    })
    setup?.(p)
  })
}

async function open(project: StoredProject) {
  const utils = await renderRoute(`/build/${project.id}/execution`)
  await screen.findByRole('list', { name: 'Runs' })
  return { ...utils, user: userEvent.setup() }
}

const stepItem = (n: number) => screen.getByRole('listitem', { name: new RegExp(`^Step ${String(n)}:`) })
const progress = () => screen.getByRole('region', { name: /Progress/ })
const runningList = () => within(progress()).queryByRole('list', { name: 'Running steps' })
function liveRegion() {
  const region = progress().querySelector('[aria-live]')
  if (!region) {
    throw new Error('no live region')
  }
  return region
}
const wait = (kind: StepWait['kind'], steps: number[], reason: string): Partial<StoredExecutionStep> => ({ waits: { kind, steps, reason } })

describe('Several steps at once (FR-638)', () => {
  it('FR638_one_running_step_reads_as_before', async () => {
    await open(seed([done, running, {}]))

    expect(within(progress()).getByText('Running step 2: Step 2 title')).toBeInTheDocument()
    expect(runningList()).not.toBeInTheDocument()
    expect(stepItem(2)).toHaveAttribute('aria-current', 'step')
    expect(within(stepItem(2)).getByText('(running now)')).toBeInTheDocument()
    expect(screen.getAllByText('(running now)')).toHaveLength(1)
    expect(screen.queryByRole('button', { name: 'Start execution' })).not.toBeInTheDocument()
  })

  it('FR638_two_running_steps_are_both_shown_and_the_third_says_which_step_it_waits_for', async () => {
    const project = seed([done, running, running, wait('clash', [3], 'shares App.tsx with step 3')])
    await open(project)

    expect(liveRegion()).toHaveTextContent(/^Running steps 2 and 3$/)
    const links = within(runningList() ?? progress()).getAllByRole('link')
    expect(links.map((l) => l.textContent)).toEqual(['Step 2: Step 2 title', 'Step 3: Step 3 title'])
    for (const [i, link] of links.entries()) {
      expect(link).toHaveAttribute('href', `#${stepItem(i + 2).id}`)
    }
    for (const n of [2, 3]) {
      expect(within(stepItem(n)).getByText('(running now)')).toBeInTheDocument()
    }
    // aria-current marks one item of a set: the lowest running step.
    expect(stepItem(2)).toHaveAttribute('aria-current', 'step')
    expect(stepItem(3)).not.toHaveAttribute('aria-current')
    expect(within(stepItem(4)).getByText('Waiting: shares App.tsx with step 3.')).toBeVisible()
  })

  it('FR638_three_running_steps_pause_together', async () => {
    const project = seed([running, running, running])
    const { user } = await open(project)

    expect(liveRegion()).toHaveTextContent(/^Running steps 1, 2 and 3$/)
    expect(within(runningList() ?? progress()).getAllByRole('listitem')).toHaveLength(3)

    await user.click(screen.getByRole('button', { name: 'Pause execution' }))
    expect(await screen.findByText('Execution will pause after the running steps.')).toBeInTheDocument()
    expect(liveRegion()).toHaveTextContent('Pausing: steps 1, 2 and 3 finish, then no new step starts until execution is resumed.')
  })

  it('FR638_a_running_step_link_opens_its_collapsed_run_and_focuses_the_step', async () => {
    const { user } = await open(seed([running, running]))
    const toggle = screen.getByRole('button', { name: /^Implementation plan v1/ })
    await user.click(toggle)
    expect(screen.queryByRole('list', { name: 'Execution steps' })).not.toBeInTheDocument()

    await user.click(within(runningList() ?? progress()).getByRole('link', { name: 'Step 2: Step 2 title' }))

    expect(toggle).toHaveAttribute('aria-expanded', 'true')
    expect(stepItem(2)).toHaveFocus()
  })

  it('FR638_two_blocked_steps_wait_for_their_gates', async () => {
    const blocked = { status: 'blocked', attempt: 4 } as const
    await open(seed([blocked, blocked, wait('blocked_step', [1, 2], 'steps 1 and 2 are blocked')]))

    expect(
      within(stepItem(3)).getByText('Waiting: steps 1 and 2 are blocked. New steps start once an Owner decides their escalation gates.'),
    ).toBeVisible()
  })

  it('FR635_the_plan_decides_whether_its_steps_show_the_plan_fields', async () => {
    await open(seed([{ sections: ['5. Data'], read: [], shared: null }, {}]))

    expect(stepItem(1)).toHaveTextContent('Spec sections5. DataFiles to readNoneShared resourcesNot stated')
    expect(stepItem(2)).toHaveTextContent('Spec sectionsNot statedFiles to readNot statedShared resourcesNot stated')
  })

  it('FR635_steps_of_a_plan_without_the_fields_do_not_mention_them', async () => {
    await open(seed([{}, {}]))

    expect(screen.queryByText('Spec sections')).not.toBeInTheDocument()
  })

  it.each([
    ['dependencies', 'depends on steps 1 and 2', 'Waiting: depends on steps 1 and 2.'],
    ['blocked_step', 'step 2 is blocked', 'Waiting: step 2 is blocked. New steps start once an Owner decides its escalation gate.'],
    ['rate_limit', "the provider's rate limit has been reached", "Waiting: the provider's rate limit has been reached. New steps start again when it passes."],
    ['clash', 'reads api.ts, which step 1 changes', 'Waiting: reads api.ts, which step 1 changes.'],
    ['limit', 'at most 2 steps run at once', 'Waiting: at most 2 steps run at once.'],
  ] as const)('FR638_a_step_that_waits_for_%s_says_so', async (kind, reason, text) => {
    await open(seed([running, {}, wait(kind, [], reason)]))

    expect(within(stepItem(3)).getByText(text)).toBeVisible()
    expect(within(stepItem(2)).queryByText(/^Waiting/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Start execution' })).not.toBeInTheDocument()
  })

  it('FR638_a_rate_limit_with_nothing_running_is_what_the_progress_waits_for', async () => {
    await open(
      seed([done, wait('rate_limit', [], "the provider's rate limit has been reached")], (p) => {
        p.executionStarted = true
      }),
    )

    expect(liveRegion()).toHaveTextContent("Waiting: the provider's rate limit has been reached. New steps start again when it passes.")
  })

  it('FR638_a_blocked_step_lets_the_running_one_finish_and_says_nothing_new_starts', async () => {
    await open(seed([{ status: 'blocked', attempt: 4 }, running]))

    expect(liveRegion()).toHaveTextContent('Running step 2: Step 2 title. No new step starts, because step 1 is blocked.')
  })

  it('FR638_low_disk_space_says_so_and_does_not_offer_start', async () => {
    await open(seed([running, wait('disk_space', [1], 'less than 1 GB of disk space is free, so steps run one at a time')]))

    expect(within(stepItem(2)).getByText('Waiting: less than 1 GB of disk space is free, so steps run one at a time.')).toBeVisible()
    expect(screen.queryByRole('button', { name: 'Start execution' })).not.toBeInTheDocument()
  })

  it('FR638_an_unknown_wait_kind_shows_its_reason_and_does_not_offer_start', async () => {
    await open(seed([running, wait('later_kind' as StepWait['kind'], [], 'something new')]))

    expect(within(stepItem(2)).getByText('Waiting: something new.')).toBeVisible()
    expect(screen.getByRole('button', { name: 'Pause execution' })).toBeEnabled()
    expect(screen.queryByRole('button', { name: 'Start execution' })).not.toBeInTheDocument()
  })

  describe('on hold after a job failed for good', () => {
    const held = wait('on_hold', [2], 'execution stopped because step 2 failed; start it again to go on')
    const sentence = 'Execution stopped because step 2 failed; start it again to go on.'

    it('FR638_start_is_offered_beside_the_reason_while_another_step_runs', async () => {
      const { user } = await open(seed([running, held]))

      expect(within(stepItem(2)).getByText(/^Waiting: execution stopped because step 2 failed/)).toBeVisible()
      expect(screen.getByRole('button', { name: 'Pause execution' })).toBeEnabled()
      const start = screen.getByRole('button', { name: 'Start execution' })
      expect(start).toBeEnabled()
      expect(start).toHaveAccessibleDescription(sentence)
      expect(screen.getByText(sentence).closest('[aria-live="polite"]')).toBeInTheDocument()
      await user.click(start)
      expect(await screen.findByText('Execution started.')).toBeInTheDocument()
      expect(requestsTo('POST', '/execution/start')).toHaveLength(1)

      // The hold is over: Start, its note and the step's wait go, and the focus Start had is on Pause.
      await waitFor(() => {
        expect(screen.queryByRole('button', { name: 'Start execution' })).not.toBeInTheDocument()
      })
      expect(screen.queryByText(sentence)).not.toBeInTheDocument()
      expect(within(stepItem(2)).queryByText(/^Waiting/)).not.toBeInTheDocument()
      await waitFor(() => {
        expect(screen.getByRole('button', { name: 'Pause execution' })).toHaveFocus()
      })
    })

    it('FR638_a_second_click_while_start_is_pending_sends_nothing', async () => {
      const answer = new EventTarget()
      let posts = 0
      server.use(
        http.post('*/api/projects/:id/execution/start', async () => {
          posts += 1
          await new Promise((resolve) => {
            answer.addEventListener('send', resolve)
          })
          // No response: the mock API's own handler answers.
        }),
      )
      const { user } = await open(seed([running, held]))
      await user.click(screen.getByRole('button', { name: 'Start execution' }))
      const pending = await screen.findByRole('button', { name: 'Starting…' })
      expect(screen.getByRole('button', { name: 'Pause execution' })).toBeDisabled()
      await user.click(pending)
      answer.dispatchEvent(new Event('send'))

      expect(await screen.findByText('Execution started.')).toBeInTheDocument()
      expect(posts).toBe(1)
    })

    it('FR638_focus_the_user_moved_elsewhere_stays_there', async () => {
      const project = seed([running, held])
      const { live } = await open(project)
      screen.getByRole('button', { name: 'Start execution' }).focus()
      const elsewhere = within(stepItem(1)).getByRole('button', { name: /^Show attempt history/ })
      elsewhere.focus()

      Object.assign(project.executionSteps[1] ?? {}, { waits: null })
      live.latest.emit(projectEvent(project.id, 'step', { type: 'EXECUTION_STARTED' }))
      await waitFor(() => {
        expect(screen.queryByRole('button', { name: 'Start execution' })).not.toBeInTheDocument()
      })
      expect(elsewhere).toHaveFocus()
    })

    it('FR638_with_no_control_left_the_progress_heading_takes_the_focus', async () => {
      const project = seed([done, held], (p) => {
        p.executionStarted = false
      })
      const { live } = await open(project)
      screen.getByRole('button', { name: 'Start execution' }).focus()

      Object.assign(project.executionSteps[1] ?? {}, done, { waits: null })
      syncExecutionState(project)
      live.latest.emit(projectEvent(project.id, 'step', { type: 'STEP_COMPLETED' }))
      await waitFor(() => {
        expect(within(progress()).getByRole('heading', { name: 'Progress' })).toHaveFocus()
      })
    })

    it('FR638_on_hold_and_paused_names_resume_which_is_the_button_there', async () => {
      await open(
        seed([done, held], (p) => {
          p.executionPaused = true
        }),
      )

      const text = 'xecution stopped because step 2 failed; resume it to go on.'
      expect(screen.getByRole('button', { name: 'Resume execution' })).toHaveAccessibleDescription(`E${text}`)
      expect(within(stepItem(2)).getByText(`Waiting: e${text}`)).toBeVisible()
      expect(screen.queryByText(/start it again/)).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Start execution' })).not.toBeInTheDocument()
    })

    it('FR638_start_explains_the_hold_when_nothing_runs', async () => {
      await open(
        seed([done, held], (p) => {
          p.executionStarted = false
        }),
      )

      expect(screen.getAllByRole('button', { name: /execution$/ })).toHaveLength(1)
      expect(screen.getByRole('button', { name: 'Start execution' })).toHaveAccessibleDescription(sentence)
    })
  })
})

describe("A change that didn't fit the branch (FR-637)", () => {
  it('FR637_a_step_that_ran_before_says_so_and_never_reads_not_attempted_yet', async () => {
    await open(
      seed([running, { attempt: 0, joinFailures: 1 }, { ...running, joinFailures: 2 }, { ...done, joinFailures: 0 }, {}], (p) => {
        const second = p.executionSteps[1]
        if (second) {
          seedStepAttempts(p, second, [{ outcome: 'error' }])
        }
      }),
    )

    expect(within(stepItem(2)).getByText("An earlier change of this step didn't fit the branch.")).toBeVisible()
    expect(within(stepItem(2)).getByText('Runs again')).toBeInTheDocument()
    expect(within(stepItem(2)).queryByText('Not attempted yet')).not.toBeInTheDocument()
    expect(within(stepItem(2)).getByRole('button', { name: 'Show attempt history (1) of step 2' })).toBeInTheDocument()
    expect(within(stepItem(3)).getByText("Earlier changes of this step didn't fit the branch, so no other step runs beside it.")).toBeVisible()
    expect(within(stepItem(4)).queryByText(/didn't fit/)).not.toBeInTheDocument()
    expect(within(stepItem(5)).getByText('Not attempted yet')).toBeInTheDocument()
  })
})

describe('Live changes with several steps (FR-638)', () => {
  it('FR638_events_out_of_order_never_bring_back_a_finished_step', async () => {
    const project = seed([running, running, wait('limit', [1, 2], 'at most 2 steps run at once')])
    const { live } = await open(project)
    const [first, , third] = project.executionSteps
    if (!first || !third) {
      throw new Error('seed')
    }

    // The next read of the steps started before step 1 finished, and answers last.
    const stale = structuredClone(project.executionSteps)
    const plan = project.artifacts.find((a) => a.type === 'implementation_plan')
    let staleServed = false
    server.use(
      http.get(
        '*/api/projects/:id/execution/steps',
        async () => {
          await delay(150)
          staleServed = true
          return HttpResponse.json<Schemas['ExecutionStepsDto']>({
            plan: { artifactId: plan?.id ?? '', type: 'implementation_plan', version: 1, status: 'locked' },
            steps: stale,
            currentStepNumber: 1,
            runningStepNumbers: [1, 2],
          })
        },
        { once: true },
      ),
    )
    live.latest.emit(projectEvent(project.id, 'step', { type: 'STEP_STARTED' }))

    Object.assign(first, done)
    Object.assign(third, running, { waits: null })
    syncExecutionState(project)
    // Step 3's start arrives before step 1's completion, and step 1's own start last of all.
    for (const type of ['STEP_STARTED', 'STEP_COMPLETED', 'STEP_STARTED']) {
      live.latest.emit(projectEvent(project.id, 'step', { type }))
    }

    await waitFor(() => {
      expect(liveRegion()).toHaveTextContent(/^Running steps 2 and 3$/)
    })
    await waitFor(() => {
      expect(staleServed).toBe(true)
    })
    await new Promise((resolve) => setTimeout(resolve, 100))
    expect(liveRegion()).toHaveTextContent(/^Running steps 2 and 3$/)
    expect(within(stepItem(1)).getByText('Completed', { selector: 'span' })).toBeInTheDocument()
  })

  it('FR638_the_live_region_changes_only_when_what_runs_changes', async () => {
    const project = seed([running, running, {}])
    const { live } = await open(project)
    const region = liveRegion()
    expect(region).toHaveAttribute('aria-atomic', 'true')
    // Nothing that ticks (start times) and no second live region inside it.
    expect(region.querySelector('time, [role="status"], [aria-live]')).toBeNull()

    let changes = 0
    const observer = new MutationObserver(() => {
      changes += 1
    })
    observer.observe(region, { childList: true, characterData: true, subtree: true })

    // Step 3 gets a reason, and the runs new usage: the step shows it, the region stays silent.
    Object.assign(project.executionSteps[2] ?? {}, wait('limit', [1, 2], 'at most 2 steps run at once'))
    live.latest.emit(projectEvent(project.id, 'run', { type: 'RUN_COMPLETED' }))
    await within(stepItem(3)).findByText(/^Waiting: at most 2/)
    expect(changes).toBe(0)

    Object.assign(project.executionSteps[0] ?? {}, done)
    syncExecutionState(project)
    live.latest.emit(projectEvent(project.id, 'step', { type: 'STEP_COMPLETED' }))
    await waitFor(() => {
      expect(region).toHaveTextContent(/^Running step 2: Step 2 title$/)
    })
    observer.disconnect()
    expect(changes).toBeGreaterThan(0)
  })
})

describe('Usage per step (FR-638)', () => {
  const usage = (n: number) => within(stepItem(n)).getByLabelText('Usage')

  it('FR638_shows_tokens_cached_share_tool_calls_and_continuations', async () => {
    await open(seed([{ ...done, continuations: 1, usage: workedExampleUsage, toolCallCount: 95 }]))

    expect(usage(1)).toHaveTextContent('Tokens in / out520,000 / 5,000')
    expect(usage(1)).toHaveTextContent('Input from cache76.9%')
    expect(usage(1)).toHaveTextContent('Tool calls95')
    expect(within(stepItem(1)).getByText('Attempt 1 of 4, 1 continuation')).toBeInTheDocument()
  })

  it('FR638_unknown_values_are_never_shown_as_0', async () => {
    const noSplit = { ...mockUsage(1000, 50, null), cachedInputTokens: null, cacheWriteTokens: null, cachedShare: null }
    await open(
      seed([
        running, // its first conversation is still going on
        { ...running, attempt: 2, usage: mockUsage(1000, 50, null), toolCallCount: 0 },
        { ...done, usage: noSplit, toolCallCount: 4 },
        done,
        {},
      ]),
    )

    expect(usage(1)).toHaveTextContent('Tokens in / outNot known yetInput from cacheNot known yetTool callsNot known yet')
    // A real 0: the ended conversation made no tool calls.
    expect(usage(2)).toHaveTextContent('Tokens in / out so far1,000 / 50Input from cache60%Tool calls so far0')
    expect(usage(3)).toHaveTextContent('Input from cacheNot knownTool calls4')
    expect(usage(4)).toHaveTextContent('Tokens in / outNot recordedInput from cacheNot recordedTool callsNot recorded')
    expect(within(stepItem(5)).queryByLabelText('Usage')).not.toBeInTheDocument()
  })

  it('FR638_an_attempt_shows_the_cached_share_of_its_run', async () => {
    const project = seed([done], (p) => {
      const [first] = p.executionSteps
      if (first) {
        const run = { id: 'run-1', agent: 'code_generator', agentKey: null, model: 'm', inputTokens: 520_000, outputTokens: 5_000, durationMs: 1, status: 'succeeded' } as const
        seedStepAttempts(p, first, [{ run: { ...run, usage: workedExampleUsage } }, { run: { ...run, id: 'run-2' } }])
      }
    })
    const { user } = await open(project)
    await user.click(within(stepItem(1)).getByRole('button', { name: /^Show attempt history/ }))

    const attempts = await within(stepItem(1)).findByRole('list', { name: 'Attempts of step 1' })
    expect(within(attempts).getByRole('listitem', { name: 'Attempt 1' })).toHaveTextContent('Input from cache76.9%')
    expect(within(attempts).getByRole('listitem', { name: 'Attempt 2' })).toHaveTextContent('Input from cacheNot recorded')
  })
})
