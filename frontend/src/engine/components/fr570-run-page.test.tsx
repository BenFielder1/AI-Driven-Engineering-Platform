import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { beforeEach, describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { careersDefinitions, jobApplicationDefinition } from '../../mocks/handlers/careers'
import { runControlDb } from '../../mocks/handlers/engine-run-control'
import { seedPipelineRun } from '../../mocks/handlers/pipeline-store'
import type { StoredProject } from '../../mocks/handlers/projects'
import { renderWithProviders } from '../../test/render'
import { RunGraph } from '../canvas/run-graph'
import { PipelineView } from '../pages/pipeline-view'
import type { PipelineAccess } from '../run-control/access'
import { installRunControlMocks, memberOf } from '../run-control/pipeline-harness.test-utils'
import { TIMELINE_VERBOSITY_STORAGE_KEY } from './timeline-model'

type Item = Omit<Schemas['PipelineTimelineItemDto'], 'id' | 'at'>

const entered = (stageId: string, fields: Partial<Item> = {}): Item => ({ kind: 'stage_entered', stageId, iteration: 1, checkpoint: 1, ...fields })
const agentRun = (stageId: string, agentKey: string, fields: Partial<Item> = {}): Item => ({ kind: 'agent_run', stageId, agentKey, agentRunStatus: 'succeeded', ...fields })
const version = (stageId: string, artifactKey: string, artifactVersion = 1): Item => ({ kind: 'artifact_version', stageId, artifactKey, artifactVersion, artifactStatus: 'locked' })

/** A job-application run waiting at its approval gate, with two versions of the tailored CV (`padding` more scout runs). */
function seedWaitingRun(project: StoredProject, padding = 0) {
  return seedPipelineRun(project, {
    definition: jobApplicationDefinition,
    current: 'review',
    packStatus: 'reviewing',
    status: 'waiting_on_gate',
    completedStages: ['scout', 'assess', 'score', 'tailor', 'letter', 'render'],
    timeline: [
      entered('scout'),
      ...Array.from({ length: padding }, () => agentRun('scout', 'job-scout')),
      agentRun('scout', 'job-scout'),
      version('scout', 'job'),
      entered('tailor'),
      agentRun('tailor', 'cv-tailor'),
      version('tailor', 'tailored_cv'),
      agentRun('tailor', 'cv-tailor'),
      version('tailor', 'tailored_cv', 2),
      entered('review'),
      { kind: 'gate_created', stageId: 'review', gateType: 'application_approval', gateStatus: 'pending' },
    ],
    artifacts: [
      { key: 'job', versions: [{ status: 'locked', content: '{"company":"Example Ltd"}' }] },
      { key: 'tailored_cv', versions: [{ status: 'locked', content: '{"summary":"one"}' }, { status: 'locked', content: '{"summary":"two"}' }] },
    ],
    gates: [{ type: 'application_approval', title: 'Application approval', status: 'pending' }],
  })
}

/** A run that failed in "Tailor the CV" after three attempts. */
function seedFailedRun(project: StoredProject) {
  const error = 'PROVIDER_ERROR: 529 overloaded'
  return seedPipelineRun(project, {
    definition: jobApplicationDefinition,
    current: 'tailor',
    packStatus: 'tailoring',
    status: 'failed',
    completedStages: ['scout', 'assess', 'score'],
    timeline: [
      entered('scout'),
      entered('tailor', { outcome: 'failed', error }),
      agentRun('tailor', 'cv-tailor', { agentRunStatus: 'failed', error }),
      agentRun('tailor', 'cv-tailor', { agentRunStatus: 'failed', error }),
      agentRun('tailor', 'cv-tailor', { agentRunStatus: 'failed', error }),
    ],
    artifacts: [],
  })
}

function Harness({ projectId, access }: { projectId: string; access: PipelineAccess }) {
  const [runId, setRunId] = useState<string | undefined>(undefined)
  return (
    <PipelineView
      projectId={projectId}
      runId={runId}
      onRunChange={setRunId}
      replayLink={() => null}
      runLink={() => null}
      documentTitle="Pipeline"
      access={access}
      runGraph={(run, _definition, canAct) => <RunGraph run={run} canAct={canAct} />}
    />
  )
}

async function openRun(role: 'owner' | 'viewer', seed: (project: StoredProject) => unknown) {
  const { project, access } = memberOf(role)
  seed(project)
  const utils = renderWithProviders(<Harness projectId={project.id} access={access} />)
  const timeline = await screen.findByRole('region', { name: 'Timeline' })
  await within(timeline).findByText('Entered Scout the posting')
  return { ...utils, timeline, user: userEvent.setup(), project, access }
}

const entryStages = (timeline: HTMLElement) =>
  within(within(timeline).getByRole('list', { name: 'Timeline, oldest first' }))
    .getAllByRole('listitem')
    .map((li) => li.getAttribute('data-stage-id'))

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions.push(...careersDefinitions)
})

describe('FR-570: the activity timeline beside the run graph', () => {
  it('FR570_select_node_filters_until_clear: selecting "Tailor the CV" shows only that stage\'s entries until Clear', async () => {
    const { timeline, user } = await openRun('owner', seedWaitingRun)
    const all = entryStages(timeline).length
    const graph = screen.getByRole('region', { name: 'Run graph' })
    await user.click(within(graph).getByRole('button', { name: 'List' }))
    const list = await within(graph).findByRole('list', { name: 'Run graph, in order' })
    await user.click(await within(list).findByRole('button', { name: /^Tailor the CV,/ }))

    await waitFor(() => {
      expect(entryStages(timeline).every((s) => s === 'tailor')).toBe(true)
    })
    expect(entryStages(timeline)).toHaveLength(5)
    expect(within(timeline).getByTestId('timeline-stage-filter')).toHaveTextContent('Showing “Tailor the CV” only.')
    expect(within(timeline).getByLabelText('Stage')).toHaveValue('tailor')

    await user.click(within(timeline).getByRole('button', { name: 'Clear' }))
    expect(entryStages(timeline)).toHaveLength(all)
    expect(within(timeline).queryByTestId('timeline-stage-filter')).not.toBeInTheDocument()
    expect(within(list).getByRole('button', { name: /^Tailor the CV,/ })).toHaveAttribute('aria-pressed', 'false')
  })

  it('FR570_kind_filter_and_verbosity: Gates only; Summary hides agent runs and is remembered', async () => {
    const { timeline, user, unmount, project, access } = await openRun('owner', seedWaitingRun)
    await user.selectOptions(within(timeline).getByLabelText('Show'), 'Gates')
    expect(within(timeline).getAllByText('Application approval raised')).toHaveLength(1)
    expect(within(within(timeline).getByRole('list', { name: 'Timeline, oldest first' })).getAllByRole('listitem')).toHaveLength(1)
    await user.click(within(timeline).getByRole('button', { name: 'Clear' }))

    await user.click(within(timeline).getByRole('button', { name: 'Summary' }))
    expect(within(timeline).queryByText(/run in Tailor the CV/)).not.toBeInTheDocument()
    expect(within(timeline).getByText('Entered Tailor the CV')).toBeInTheDocument()
    expect(localStorage.getItem(TIMELINE_VERBOSITY_STORAGE_KEY)).toBe('summary')
    unmount()

    renderWithProviders(<Harness projectId={project.id} access={access} />)
    const again = await screen.findByRole('region', { name: 'Timeline' })
    expect(await within(again).findByRole('button', { name: 'Summary' })).toHaveAttribute('aria-pressed', 'true')
  })

  it('FR570_why_leaves_the_timeline_alone: opening Why on a run of 60+ entries announces nothing and keeps the list', async () => {
    const { timeline, user } = await openRun('owner', (project) => seedWaitingRun(project, 55))
    const before = entryStages(timeline).length
    expect(before).toBe(50)
    const why = await screen.findByRole('button', { name: /^Why: / })
    await user.click(why)
    const region = await screen.findByRole('region', { name: why.textContent })
    // The panel has read the whole timeline (two pages) through its own query.
    await waitFor(() => {
      expect(within(region).queryByText('Loading what made this…')).not.toBeInTheDocument()
    })
    expect(entryStages(timeline)).toHaveLength(before)
    expect(within(timeline).getByTestId('timeline-live-region')).toHaveTextContent('')
  })

  it('FR570_current_step_pinned: the current stage and its §4.127 word sit at the top', async () => {
    const owner = await openRun('owner', seedWaitingRun)
    const step = within(owner.timeline).getByTestId('timeline-current-step')
    expect(step).toHaveTextContent('Review and send it yourself')
    expect(step).toHaveTextContent('Waiting for you')
    expect(step).toHaveTextContent(/Last event: gate raised/)
    owner.unmount()

    const viewer = await openRun('viewer', seedWaitingRun)
    expect(within(viewer.timeline).getByTestId('timeline-current-step')).toHaveTextContent('Waiting for approval')
  })
})

describe('FR-572: receipts in the run timeline', () => {
  it('FR572_artifact_version_receipts: opens the version, and its changes from the previous version', async () => {
    const { timeline, user } = await openRun('owner', seedWaitingRun)
    await user.click(within(timeline).getByRole('button', { name: 'Open Tailored CV v1' }))
    const artifacts = screen.getByRole('region', { name: 'Artifacts' })
    await waitFor(() => {
      expect(within(artifacts).getByLabelText('Tailored CV version')).toHaveValue('1')
    })

    await user.click(within(timeline).getByRole('button', { name: 'Changes in Tailored CV v2 from the previous version' }))
    await waitFor(() => {
      expect(within(artifacts).getByRole('button', { name: 'Changes from v1' })).toHaveAttribute('aria-pressed', 'true')
    })
    expect(within(artifacts).getByLabelText('Tailored CV version')).toHaveValue('2')
    // v1 has no previous version, so it offers no changes.
    expect(within(timeline).queryByRole('button', { name: 'Changes in Tailored CV v1 from the previous version' })).not.toBeInTheDocument()

    // Picking a stage afterwards still opens that stage's artefact: the newest request wins.
    await user.selectOptions(within(timeline).getByLabelText('Stage'), 'scout')
    await waitFor(() => {
      expect(within(within(artifacts).getByRole('list', { name: 'Artifacts' })).getByRole('button', { current: true })).toHaveTextContent(/Job/)
    })
  })

  it('FR572_gate_entry_opens_its_card: a gate entry focuses its gate card', async () => {
    const { timeline, user } = await openRun('owner', seedWaitingRun)
    const card = (await screen.findAllByTestId('run-gate'))[0]
    await user.click(within(timeline).getByRole('button', { name: 'Open the gate card for Application approval' }))
    expect(document.activeElement).toBe(card)
  })
})

describe('FR-571: a run that failed after three attempts', () => {
  it('FR571_failed_after_three_attempts: the callout states the failure, "Tried 3 times", and the actions the run allows', async () => {
    const { timeline, user } = await openRun('owner', seedFailedRun)
    const callout = screen.getByRole('group', { name: 'Run failure' })
    expect(callout).toHaveTextContent('The run failed at “Tailor the CV”')
    expect(callout).toHaveTextContent('The model provider returned an error.')
    expect(callout).toHaveTextContent('529 overloaded')
    await waitFor(() => {
      expect(callout).toHaveTextContent('Tried 3 times, then stopped the run at “Tailor the CV”.')
    })
    expect(callout).toHaveTextContent('Run it again in a moment, or choose another model.')
    expect(callout).not.toHaveTextContent('PROVIDER_ERROR')
    // The actions this run allows: show the failed stage's entries, and Start run (a new run) at the top of the page.
    expect(screen.getByRole('button', { name: 'Start run' })).toBeInTheDocument()
    await user.click(within(callout).getByRole('button', { name: 'Show this stage’s timeline' }))
    await waitFor(() => {
      expect(entryStages(timeline).every((s) => s === 'tailor')).toBe(true)
    })

    // The stage entry in the timeline says the same, and its three failed attempts aren't bare codes either.
    const stageError = within(timeline).getByRole('group', { name: 'Stage error' })
    expect(stageError).toHaveTextContent('Tried 3 times, then stopped the run at “Tailor the CV”.')
    expect(within(timeline).getAllByRole('group', { name: 'Agent run error' })).toHaveLength(3)
  })
})
