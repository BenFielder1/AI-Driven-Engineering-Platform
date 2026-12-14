import { screen, within } from '@testing-library/react'
import { beforeEach, describe, expect, it } from 'vitest'

import { careersDefinitions, jobApplicationDefinition } from '../../mocks/handlers/careers'
import { runControlDb } from '../../mocks/handlers/engine-run-control'
import { seedPipelineRun } from '../../mocks/handlers/pipeline-store'
import { renderWithProviders } from '../../test/render'
import { PipelineView } from '../pages/pipeline-view'
import { installRunControlMocks, memberOf } from '../run-control/pipeline-harness.test-utils'

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions.push(...careersDefinitions)
})

describe('FR-569: role cards on the run page', () => {
  it('FR569_run_page: a card per agent of the pinned definition; the active stage’s agent is "Working" with the model it ran', async () => {
    const { project, access } = memberOf('viewer')
    seedPipelineRun(project, {
      definition: jobApplicationDefinition,
      current: 'tailor',
      packStatus: 'tailoring',
      status: 'running',
      completedStages: ['scout', 'assess', 'score'],
      timeline: [
        { kind: 'stage_entered', stageId: 'tailor', iteration: 1, checkpoint: 1 },
        { kind: 'agent_run', stageId: 'tailor', agentKey: 'cv-tailor', agentRunStatus: 'running', model: 'claude-opus-5-5', promptVersion: '4' },
      ],
      artifacts: [],
    })
    renderWithProviders(
      <PipelineView projectId={project.id} runId={undefined} onRunChange={() => undefined} replayLink={() => null} runLink={() => null} documentTitle="Pipeline" access={access} />,
    )
    const section = await screen.findByRole('region', { name: 'Agents' })
    const list = await within(section).findByRole('list', { name: 'Agents in this run' })
    const tailor = within(list).getByRole('article', { name: 'Cv tailor' })
    expect(tailor).toHaveTextContent(/Runs in\s*Tailor the CV/)
    expect(tailor).toHaveTextContent(/Writes\s*Tailored CV/)
    expect(await within(tailor).findByText('Working')).toBeInTheDocument()
    expect(tailor).toHaveTextContent(/Model\s*claude-opus-5-5/)
    expect(tailor).toHaveTextContent(/Prompt version\s*v4/)
    // Agents of stages that aren't active carry no state.
    const scout = within(list).getByRole('article', { name: 'Job scout' })
    expect(within(scout).queryByText('Working')).not.toBeInTheDocument()
  })
})
