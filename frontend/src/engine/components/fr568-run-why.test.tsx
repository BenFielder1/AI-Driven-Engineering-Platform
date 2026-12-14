import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { WhyPanel, WhyRowsView } from '../../components/shared/why-panel'
import { jobApplicationDefinition } from '../../mocks/handlers/careers'
import type { RunArtifact, TimelineItem } from '../api/types'
import { definitionLabels } from '../labels'
import { engineArtifactWhy, rejectedFindings, VALIDATION_REJECTED_PREFIX } from './run-why'

const item = (i: Partial<TimelineItem> & Pick<TimelineItem, 'id' | 'at' | 'kind'>): TimelineItem => i
const labels = definitionLabels(jobApplicationDefinition)

const artifacts: RunArtifact[] = [
  { key: 'job', title: 'Job', versions: [{ id: 'j1', version: 1, status: 'locked', hash: 'h', createdAt: '2026-12-01T10:00:00Z' }] },
  {
    key: 'fit',
    title: 'Fit',
    versions: [
      { id: 'f2', version: 2, status: 'locked', hash: 'h', createdAt: '2026-12-01T12:00:00Z' },
      { id: 'f1', version: 1, status: 'superseded', hash: 'h', createdAt: '2026-12-01T10:30:00Z' },
    ],
  },
] as RunArtifact[]

const timeline: TimelineItem[] = [
  item({ id: 't1', at: '2026-12-01T11:00:00Z', kind: 'stage_entered', stageId: 'tailor' }),
  item({ id: 't2', at: '2026-12-01T11:01:00Z', kind: 'agent_run', stageId: 'tailor', agentKey: 'cv-tailor', agentRunId: 'a1', model: 'claude-x', promptVersion: '3', error: `${VALIDATION_REJECTED_PREFIX}Claim "led a team of 12" has no evidence in the master CV.` }),
  item({ id: 't3', at: '2026-12-01T11:02:00Z', kind: 'agent_run', stageId: 'tailor', agentKey: 'cv-fact-checker', agentRunId: 'fc1', model: 'claude-x', promptVersion: '1' }),
  item({ id: 't4', at: '2026-12-01T11:03:00Z', kind: 'agent_run', stageId: 'tailor', agentKey: 'cv-tailor', agentRunId: 'a2', model: 'claude-x', promptVersion: '3', feedback: 'findings' }),
  item({ id: 't5', at: '2026-12-01T11:04:00Z', kind: 'artifact_version', stageId: 'tailor', artifactKey: 'tailored_cv', artifactVersion: 1, artifactId: 'cv1', agentRunId: 'a2' }),
]

const version = { id: 'cv1', key: 'tailored_cv', version: 1, createdAt: '2026-12-01T11:04:00Z', agentRunId: 'a2', createdBy: null }

describe('FR-568: the Why rows of an engine artefact', () => {
  const why = engineArtifactWhy({
    version,
    items: timeline,
    definition: jobApplicationDefinition,
    artifacts,
    run: { pinnedArtifacts: [{ key: 'master_cv', artifactId: 'm', version: 4 }] },
    labels,
  })

  it('FR568_made_by: the producing agent run: role, model and prompt version', () => {
    expect(why.madeBy).toEqual({ kind: 'agent', role: 'Cv tailor', model: 'claude-x', promptVersion: 'v3' })
  })

  it('FR568_inputs: the stage inputs at the pinned or then-newest version', () => {
    expect(why.inputs.map((i) => `${i.title} v${String(i.version)}`)).toEqual(['Master CV v4', 'Job v1', 'Fit v1'])
  })

  it('FR568_acceptance_failed_check: an artefact with a failed check lists it as failed with its finding', () => {
    expect(why.checks).toEqual([
      { id: 'attempt-t2', name: 'Output checks, attempt 1', result: 'failed', findings: ['Claim "led a team of 12" has no evidence in the master CV.'] },
      { id: 'attempt-t4', name: 'Output checks, attempt 2', result: 'passed', findings: [] },
    ])
  })

  it('FR568_retries: two attempts of the producing agent (the fact checker isn’t one), with why', () => {
    expect(why.retries).toEqual({ attempts: 2, reasons: ['Attempt 1 failed the stage’s checks.'] })
  })

  it('FR568_panel_lists_failed_check: the rendered panel shows the failed check and its finding', () => {
    render(<WhyRowsView rows={{ checks: why.checks }} />)
    const checks = within(screen.getByRole('list', { name: 'Checks' }))
    const failed = checks.getAllByRole('listitem').find((li) => li.dataset.result === 'failed')
    expect(failed).toHaveTextContent('Failed')
    expect(failed).toHaveTextContent('Claim "led a team of 12" has no evidence in the master CV.')
  })

  it('FR568_code_and_person: a handler’s output says the pack’s code made it; a person’s names them', () => {
    const code = engineArtifactWhy({ version: { ...version, key: 'application_pack', agentRunId: null }, items: [], definition: jobApplicationDefinition, artifacts, run: undefined, labels })
    expect(code.madeBy).toEqual({ kind: 'code', stage: '“Render the application”' })
    const person = engineArtifactWhy({ version: { ...version, key: 'submission', agentRunId: null, createdBy: { name: 'Ada' } }, items: [], definition: jobApplicationDefinition, artifacts, run: undefined, labels })
    expect(person.madeBy).toEqual({ kind: 'person', name: 'Ada' })
  })

  it('FR568_rejected_findings: only validation rejections are check findings', () => {
    expect(rejectedFindings(`${VALIDATION_REJECTED_PREFIX}a\nb`)).toEqual(['a', 'b'])
    expect(rejectedFindings('PROVIDER_ERROR: timeout')).toBeNull()
  })
})

describe('FR-568: the Why panel is a keyboard-reachable disclosure', () => {
  it('FR568_disclosure: collapsed, then a button opens the region; nothing renders while closed', async () => {
    const user = userEvent.setup()
    render(
      <WhyPanel label="Tailored CV v1">
        <WhyRowsView rows={{ madeBy: { kind: 'person', name: 'Ada' } }} />
      </WhyPanel>,
    )
    const button = screen.getByRole('button', { name: 'Why: Tailored CV v1' })
    expect(button).toHaveAttribute('aria-expanded', 'false')
    expect(screen.queryByText('Ada')).not.toBeInTheDocument()
    button.focus()
    await user.keyboard('{Enter}')
    expect(button).toHaveAttribute('aria-expanded', 'true')
    const region = screen.getByRole('region', { name: 'Why: Tailored CV v1' })
    expect(within(region).getByText('Made by')).toBeInTheDocument()
    expect(within(region).getByText('Ada')).toBeInTheDocument()
  })

  it('FR568_rows_in_order_only_present: the rows follow the spec order and absent ones are left out', () => {
    render(
      <WhyRowsView
        rows={{
          madeBy: { kind: 'agent', role: 'Cv tailor', model: 'm', provider: 'Anthropic', promptVersion: 'v3' },
          inputs: [{ id: 'job', node: 'Job v1' }],
          retries: { attempts: 2, reasons: ['Attempt 1 failed'] },
        }}
      />,
    )
    expect(screen.getAllByRole('term').map((t) => t.textContent)).toEqual(['Made by', 'Inputs used', 'Retries'])
    expect(screen.getByText('Model m (Anthropic)')).toBeInTheDocument()
  })

  it('FR568_nothing_recorded: an empty panel says so', () => {
    render(<WhyRowsView rows={{}} />)
    expect(screen.getByText('Nothing is recorded about how this was made.')).toBeInTheDocument()
  })
})
