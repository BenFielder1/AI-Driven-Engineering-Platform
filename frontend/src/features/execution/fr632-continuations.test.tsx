import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { seedExecution, seedStepAttempts } from '../../mocks/handlers/execution'
import type { StoredProject } from '../../mocks/handlers/projects'
import { seedRun } from '../../mocks/handlers/runs'
import { seedProjectAs } from '../../test/artifacts'
import { renderRoute } from '../../test/render'
import type { StepAttempt, StepAttemptRun } from './execution-api'

const conversation = (id: string, toolCallCount: number, continuationOf: string | null): StepAttemptRun => ({
  id,
  agent: 'code_generator',
  agentKey: null,
  model: 'claude-opus-5-5',
  inputTokens: 1_000,
  outputTokens: 500,
  durationMs: 10_000,
  status: 'succeeded',
  continuationOf,
  toolCallCount,
})

/** §4.136's example: the first conversation stops at 80 calls, the continuation needs 15 more. */
function continued(): Partial<StepAttempt> {
  const first = conversation('run-first', 80, null)
  const second = conversation('run-second', 15, 'run-first')
  return { outcome: 'accepted', conversations: [first, second], run: second, continuations: 1, toolCallCount: 95 }
}

async function openAttempts(setup: (p: StoredProject) => void) {
  const project = seedProjectAs('viewer', setup)
  const user = userEvent.setup()
  await renderRoute(`/build/${project.id}/execution`)
  const step = await screen.findByRole('listitem', { name: 'Step 1: Step 1 title' })
  await user.click(await within(step).findByRole('button', { name: /^Show attempt history/ }))
  const attempts = await within(step).findByRole('list', { name: 'Attempts of step 1' })
  return { project, step, attempt: within(attempts).getByRole('listitem', { name: 'Attempt 1' }) }
}

describe('Continued attempts (FR-631, FR-632)', () => {
  it('FR632_a_continued_attempt_shows_95_calls_1_continuation_and_links_each_conversation', async () => {
    const { project, step, attempt } = await openAttempts((p) => {
      const [first] = seedExecution(p, 1, (steps) => {
        Object.assign(steps[0] ?? {}, { status: 'completed', attempt: 1, continuations: 1 })
      })
      if (first) {
        seedStepAttempts(p, first, [continued()])
      }
    })

    expect(within(step).getByText('Attempt 1 of 4, 1 continuation')).toBeInTheDocument()
    expect(within(attempt).getByText('1 continuation')).toBeInTheDocument()
    expect(within(attempt).getAllByText('Tool calls used')[0]?.nextElementSibling).toHaveTextContent('95')

    const items = within(within(attempt).getByRole('list', { name: 'Conversations of attempt 1' })).getAllByRole('listitem')
    expect(items).toHaveLength(2)
    expect(items[0]).toHaveTextContent('Conversation 1')
    expect(items[0]).toHaveTextContent('Tool calls used80')
    expect(items[1]).toHaveTextContent('Conversation 2 (continues conversation 1)')
    expect(items[1]).toHaveTextContent('Tool calls used15')
    for (const [i, id] of ['run-first', 'run-second'].entries()) {
      expect(
        within(attempt).getByRole('link', { name: `Details of the agent run for attempt 1, conversation ${String(i + 1)}` }),
      ).toHaveAttribute('href', `/build/${project.id}/runs?run=${id}`)
    }
  })

  it('FR632_two_continuations_read_in_the_plural_and_none_is_not_mentioned', async () => {
    const project = seedProjectAs('viewer', (p) => {
      seedExecution(p, 2, (steps) => {
        Object.assign(steps[0] ?? {}, { status: 'in_progress', attempt: 1, continuations: 2 })
        Object.assign(steps[1] ?? {}, { attempt: 1, continuations: 0 })
      })
    })
    await renderRoute(`/build/${project.id}/execution`)

    expect(await screen.findByText('Attempt 1 of 4, 2 continuations')).toBeInTheDocument()
    expect(screen.getByText('Attempt 1 of 4')).toBeInTheDocument()
  })

  it('FR631_an_attempt_in_one_conversation_shows_its_tool_calls_and_no_conversation_list', async () => {
    const { attempt } = await openAttempts((p) => {
      const [first] = seedExecution(p, 1, (steps) => {
        Object.assign(steps[0] ?? {}, { status: 'completed', attempt: 1 })
      })
      if (first) {
        const run = conversation('run-only', 12, null)
        seedStepAttempts(p, first, [{ run, conversations: [run], continuations: 0, toolCallCount: 12 }])
      }
    })

    expect(within(attempt).getByText('Tool calls used').nextElementSibling).toHaveTextContent('12')
    expect(within(attempt).getByRole('link', { name: 'Details of the agent run for attempt 1' })).toBeInTheDocument()
    expect(within(attempt).queryByRole('list', { name: /^Conversations/ })).not.toBeInTheDocument()
    expect(attempt).not.toHaveTextContent('continuation')
  })

  it('FR630_a_file_the_step_removed_reads_deleted', async () => {
    const file = { path: 'src/part-1.ts', action: 'modify' as const, contentHash: 'sha256:empty', deleted: true }
    const { step, attempt } = await openAttempts((p) => {
      const [first] = seedExecution(p, 1, (steps) => {
        Object.assign(steps[0] ?? {}, { status: 'completed', attempt: 1, fileManifest: [file] })
      })
      if (first) {
        seedStepAttempts(p, first, [{ producedFiles: [file] }])
      }
    })

    const row = within(within(step).getByRole('table', { name: 'Files written by step 1', hidden: true })).getAllByRole('row', { hidden: true })[1]
    expect(row).toHaveTextContent('src/part-1.tsDeletedNone')
    expect(step).toHaveTextContent('(create, deleted)')
    expect(attempt).toHaveTextContent('Committed: src/part-1.ts (deleted)')
  })

  it('FR632_a_run_that_continues_another_links_to_it', async () => {
    let earlier = ''
    let later = ''
    const project = seedProjectAs('viewer', (p) => {
      earlier = seedRun(p, { agent: 'code_generator', model: 'earlier-model' }).id
      later = seedRun(p, { agent: 'code_generator', continuationOf: earlier }).id
    })
    const user = userEvent.setup()
    await renderRoute(`/build/${project.id}/runs?run=${later}`)

    const link = await screen.findByRole('link', { name: 'The earlier run that reached a limit' })
    expect(link).toHaveAttribute('href', `/build/${project.id}/runs?run=${earlier}`)
    await user.click(link)
    expect(await within(await screen.findByRole('dialog')).findByText('earlier-model')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'The earlier run that reached a limit' })).not.toBeInTheDocument()
  })
})
