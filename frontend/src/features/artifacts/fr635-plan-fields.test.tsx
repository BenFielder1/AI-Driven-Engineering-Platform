import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { errorMessages } from '../../lib/errors'
import { seedArtifact } from '../../mocks/handlers/artifacts'
import { createExecutionSteps, planMarkdown, planSteps, type MockPlanStep } from '../../mocks/handlers/execution'
import type { StoredProject } from '../../mocks/handlers/projects'
import { openArtifact, seedProjectAs } from '../../test/artifacts'
import { requestsTo } from '../../test/project-settings'
import { renderRoute } from '../../test/render'
import { readPlanBlock } from './plan-block'

const PLAN = 'implementation_plan'

/** Step 1 names everything, step 2 says there is nothing to name, step 3 doesn't say. */
const steps: MockPlanStep[] = planSteps(3).map((s, i) => ({
  ...s,
  ...(i === 0 ? { sections: ['4.1 Stock levels', '5. Data'], read: ['src/lib/api.ts'], shared: ['lockfile'] } : {}),
  ...(i === 1 ? { sections: [], read: [], shared: [] } : {}),
}))

const seedPlan = (setup: (p: StoredProject) => void) =>
  seedProjectAs('owner', (p) => {
    p.currentPhase = 'planning'
    setup(p)
  })

function expectFields(table: HTMLElement) {
  const [, first, second, third] = within(table).getAllByRole('row')
  expect(first).toHaveTextContent('Spec sections4.1 Stock levels5. DataFiles to readsrc/lib/api.tsShared resourceslockfile')
  expect(second).toHaveTextContent('Spec sectionsNoneFiles to readNoneShared resourcesNone')
  expect(third).toHaveTextContent('Spec sectionsNot statedFiles to readNot statedShared resourcesNot stated')
}

describe('Plan fields for small steps (FR-635)', () => {
  it('FR635_an_absent_field_and_an_empty_list_are_read_apart', () => {
    expect(readPlanBlock(planMarkdown(steps))?.map(({ sections, read, shared }) => ({ sections, read, shared }))).toEqual([
      { sections: ['4.1 Stock levels', '5. Data'], read: ['src/lib/api.ts'], shared: ['lockfile'] },
      { sections: [], read: [], shared: [] },
      { sections: null, read: null, shared: null },
    ])
  })

  it('FR635_a_draft_shows_the_fields_on_the_artifact_page', async () => {
    const project = seedPlan((p) => {
      seedArtifact(p, { type: PLAN, content: planMarkdown(steps) })
    })
    await openArtifact(project, PLAN)

    expectFields(await screen.findByRole('table', { name: /^Preview of the 3 steps/ }))
  })

  it('FR635_an_approved_plan_shows_the_fields_of_its_execution_steps', async () => {
    const project = seedPlan((p) => {
      createExecutionSteps(p, seedArtifact(p, { type: PLAN, content: planMarkdown(steps), status: 'locked' }), steps)
    })
    await openArtifact(project, PLAN)

    expectFields(await screen.findByRole('table', { name: '3 execution steps of v1' }))
  })

  it('FR635_the_planning_page_shows_the_fields', async () => {
    const project = seedPlan((p) => {
      seedArtifact(p, { type: PLAN, content: planMarkdown(steps) })
    })
    await renderRoute(`/build/${project.id}/planning`)

    expectFields(await screen.findByRole('table', { name: /^Plan steps with their specialist/ }))
  })

  it('FR635_an_older_plan_shows_no_fields_and_its_warning_in_words', async () => {
    const message = "The plan's steps will run one at a time, because no step names what it needs."
    const project = seedPlan((p) => {
      seedArtifact(p, { type: PLAN, content: planMarkdown(planSteps(2)), warnings: [{ code: 'PLAN_ONE_STEP_AT_A_TIME', message, ids: [] }] })
    })
    await renderRoute(`/build/${project.id}/planning`)

    expect(await screen.findByText('Steps will run one at a time')).toBeInTheDocument()
    expect(screen.getByText(errorMessages.PLAN_ONE_STEP_AT_A_TIME)).toBeInTheDocument()
    // The server's sentence says the same, so it isn't repeated.
    expect(screen.queryByText(message)).not.toBeInTheDocument()
    expect(screen.queryByText('Spec sections')).not.toBeInTheDocument()
  })

  it('FR635_editing_a_plan_keeps_the_fields_as_they_were', async () => {
    const project = seedPlan((p) => {
      seedArtifact(p, { type: PLAN, content: planMarkdown(steps) })
    })
    const { user } = await openArtifact(project, PLAN)
    await user.click(await screen.findByRole('button', { name: /^Edit/ }))
    const editor = await screen.findByRole<HTMLTextAreaElement>('textbox', { name: /Markdown/ })
    fireEvent.change(editor, { target: { value: editor.value.replaceAll('Step 3 title', 'Renamed') } })
    await user.click(screen.getByRole('button', { name: 'Save as new draft' }))

    await waitFor(() => {
      expect(requestsTo('POST', `/artifacts/${PLAN}`)).toHaveLength(1)
    })
    const body = requestsTo('POST', `/artifacts/${PLAN}`)[0]?.body as { content: string }
    const json = /```tevrin-plan\n([\s\S]*?)\n```/.exec(body.content)?.[1] ?? ''
    const saved = (JSON.parse(json) as { steps: MockPlanStep[] }).steps
    expect(saved).toStrictEqual(steps.map((s) => (s.number === 3 ? { ...s, title: 'Renamed' } : s)))
    expect(Object.keys(saved[2] ?? {})).not.toContain('sections')
    expectFields(await screen.findByRole('table', { name: /^Preview of the 3 steps in draft v2/ }))
  })
})
