import { render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { axeViolations, setTheme, THEMES } from '../../test/axe'
import type { PipelineDefinition, RunGate, TimelineItem } from '../api/types'
import { agentRoleStatus, rolesFromDefinitions, withPackAgents, withRunAgents, type AgentRole } from './agent-roles'
import { RoleCard } from './role-card'

const stage = (s: Partial<PipelineDefinition['stages'][number]> & { id: string }): PipelineDefinition['stages'][number] => ({
  title: s.id,
  kind: 'agent',
  status: s.id,
  agentKey: null,
  inputs: [],
  output: null,
  gate: null,
  transitions: [],
  ...s,
})

/** research → tailor (gated) → track (code) → debate (a conversation); the gate on tailor approves the tailored CV. */
const definition: PipelineDefinition = {
  pipelineId: 'job-application',
  title: 'Job application',
  version: 1,
  hash: 'h1',
  packId: 'careers',
  start: ['research'],
  stages: [
    stage({ id: 'research', title: 'Research the role', agentKey: 'researcher', inputs: ['job'], output: 'notes', transitions: [{ kind: 'on_success', to: 'tailor', on: null, title: null, maxIterations: null, maxIterationsSetting: null }] }),
    stage({
      id: 'tailor',
      title: 'Tailor the CV',
      agentKey: 'tailor',
      inputs: ['notes', 'cv'],
      output: 'tailored_cv',
      gate: { type: 'cv_approval', modes: ['strict'], approves: 'tailored_cv' },
      transitions: [
        { kind: 'on_success', to: 'track', on: null, title: null, maxIterations: null, maxIterationsSetting: null },
        { kind: 'on_reject', to: 'research', on: null, title: null, maxIterations: 3, maxIterationsSetting: null },
      ],
    }),
    stage({ id: 'track', title: 'Track the application', kind: 'code', transitions: [{ kind: 'next', to: 'debate', on: null, title: null, maxIterations: null, maxIterationsSetting: null }] }),
    stage({
      id: 'debate',
      title: 'Debate the fit',
      output: 'verdict',
      conversation: { participants: [{ agent: 'critic', role: 'sceptic' }, { agent: 'advocate', role: 'champion' }], maxTurns: 6 },
    }),
  ],
  artifacts: [
    { key: 'job', title: 'Job advert', format: 'markdown' },
    { key: 'notes', title: 'Research notes', format: 'markdown' },
    { key: 'cv', title: 'Base CV', format: 'markdown' },
    { key: 'tailored_cv', title: 'Tailored CV', format: 'markdown' },
    { key: 'verdict', title: 'Verdict', format: 'markdown' },
  ],
  statuses: [],
}

const roleOf = (roles: AgentRole[], key: string) => {
  const role = roles.find((r) => r.key === key)
  if (!role) {
    throw new Error(`No role ${key}`)
  }
  return role
}

const gate = (g: Partial<RunGate>): RunGate => ({
  id: 'g1', runId: 'r1', projectId: 'p1', type: 'cv_approval', title: 'Approve the CV', stageId: 'tailor', status: 'pending', artifactId: null, artifactKey: null, artifactVersion: null, createdAt: '2026-12-01T10:00:00Z', decidedAt: null, decidedByUserId: null, comment: null, decision: null, targetCheckpoint: null, overdue: false,
  ...g,
})

describe('FR-569: agent roles from what the API returns', () => {
  it('FR569_definition: stages, reads, writes, the gates that check an agent and its handoffs', () => {
    const roles = rolesFromDefinitions([definition])
    expect(roles.map((r) => r.key)).toEqual(['researcher', 'tailor', 'critic', 'advocate'])

    const researcher = roleOf(roles, 'researcher')
    expect(researcher.stages.map((s) => s.title)).toEqual(['Research the role'])
    expect(researcher.reads.map((r) => r.title)).toEqual(['Job advert'])
    expect(researcher.writes.map((r) => r.title)).toEqual(['Research notes'])
    // The reject edge back to research isn't a handoff; the forward edge to Tailor is.
    expect(researcher.handoffs).toEqual([{ key: 'tailor', title: 'Tailor', via: 'next' }])
    expect(researcher.gates).toEqual([])

    const tailor = roleOf(roles, 'tailor')
    expect(tailor.reads.map((r) => r.title)).toEqual(['Research notes', 'Base CV'])
    expect(tailor.gates).toEqual([{ key: 'cv_approval', title: 'Cv approval' }])
    // Through the code stage to the conversation's agents.
    expect(tailor.handoffs.map((h) => h.key)).toEqual(['critic', 'advocate'])

    const critic = roleOf(roles, 'critic')
    expect(critic.handoffs).toEqual([{ key: 'advocate', title: 'Advocate', via: 'conversation', role: 'champion' }])
    // The definition says nothing about models, tools or purpose.
    expect(critic).toMatchObject({ model: null, provider: null, purpose: null, tools: null, promptVersion: null })
  })

  it('FR569_pack: a user pack adds title, purpose, model, prompt version and tools with tiers; unused agents get a card', () => {
    const roles = withPackAgents(
      rolesFromDefinitions([definition]),
      [
        { key: 'tailor', title: 'CV tailor', description: 'Rewrites the CV for the role.', model: 'claude-opus-5-5', promptVersion: 3, tools: ['crm', 'purge', 'gone'] },
        { key: 'spare', title: 'Spare', description: ' ', model: null, promptVersion: 1, tools: [] },
      ],
      [
        { key: 'crm', title: 'CRM lookup', tier: 'read' },
        { key: 'purge', title: 'Purge records', tier: 'destructive' },
      ],
    )
    const tailor = roleOf(roles, 'tailor')
    expect(tailor).toMatchObject({ title: 'CV tailor', purpose: 'Rewrites the CV for the role.', model: 'claude-opus-5-5', promptVersion: 'v3' })
    expect(tailor.tools).toEqual([
      { key: 'crm', title: 'CRM lookup', tier: 'read' },
      { key: 'purge', title: 'Purge records', tier: 'destructive' },
      { key: 'gone', title: 'Gone', tier: null },
    ])
    // Handoffs use the pack's titles.
    expect(roleOf(roles, 'researcher').handoffs[0]?.title).toBe('CV tailor')
    expect(roles.at(-1)).toMatchObject({ key: 'spare', purpose: null, tools: [], stages: [] })
  })

  it('FR569_run: the model and prompt version each agent last ran with come from the timeline', () => {
    const items = [
      { id: '1', at: '2026-12-01T10:00:00Z', kind: 'agent_run', agentKey: 'tailor', model: 'old-model', promptVersion: '2' },
      { id: '2', at: '2026-12-01T10:05:00Z', kind: 'agent_run', agentKey: 'tailor', model: 'claude-opus-5-5', promptVersion: '3' },
    ] as TimelineItem[]
    const roles = withRunAgents(rolesFromDefinitions([definition]), items)
    expect(roleOf(roles, 'tailor')).toMatchObject({ model: 'claude-opus-5-5', promptVersion: 'v3' })
    expect(roleOf(roles, 'researcher').model).toBeNull()
  })

  it('FR569_run_status: Working while its stage is active; Waiting for you or Waiting for approval at a gate that checks it', () => {
    const tailor = roleOf(rolesFromDefinitions([definition]), 'tailor')
    const active = [{ id: 'tailor', state: 'active' as const }]
    expect(agentRoleStatus(tailor, active, [], () => false)).toEqual({ word: 'Working', style: 'info', pulse: true })
    expect(agentRoleStatus(tailor, active, [gate({})], () => true)).toMatchObject({ word: 'Waiting for you', style: 'filled' })
    expect(agentRoleStatus(tailor, active, [gate({})], () => false)).toMatchObject({ word: 'Waiting for approval', style: 'neutral' })
    expect(agentRoleStatus(tailor, active, [gate({ status: 'approved' })], () => true)?.word).toBe('Working')
    expect(agentRoleStatus(tailor, [{ id: 'tailor', state: 'completed' }], [], () => true)).toBeNull()
    // The researcher isn't checked by the tailor's gate.
    const researcher = roleOf(rolesFromDefinitions([definition]), 'researcher')
    expect(agentRoleStatus(researcher, [], [gate({})], () => true)).toBeNull()
  })

  it('FR569_run_status_same_gate_type: two gates of one type on different stages mark only the agent their stage checks', () => {
    // draft (writer) → review_draft (approval of the draft) → edit (editor) → review_edit (approval of the edit).
    const twoReviews: PipelineDefinition = {
      ...definition,
      stages: [
        stage({ id: 'draft', agentKey: 'writer', output: 'draft', transitions: [{ kind: 'next', to: 'review_draft', on: null, title: null, maxIterations: null, maxIterationsSetting: null }] }),
        stage({ id: 'review_draft', kind: 'manual', gate: { type: 'approval', modes: ['strict'], approves: 'draft' }, transitions: [{ kind: 'next', to: 'edit', on: null, title: null, maxIterations: null, maxIterationsSetting: null }] }),
        stage({ id: 'edit', agentKey: 'editor', inputs: ['draft'], output: 'edited', transitions: [{ kind: 'next', to: 'review_edit', on: null, title: null, maxIterations: null, maxIterationsSetting: null }] }),
        stage({ id: 'review_edit', kind: 'manual', gate: { type: 'approval', modes: ['strict'], approves: 'edited' } }),
      ],
    }
    const roles = rolesFromDefinitions([twoReviews])
    const writer = roleOf(roles, 'writer')
    const editor = roleOf(roles, 'editor')
    expect(writer.gateStages).toEqual(['review_draft'])
    expect(editor.gateStages).toEqual(['review_edit'])
    const pending = [gate({ type: 'approval', stageId: 'review_draft', artifactKey: 'draft' })]
    expect(agentRoleStatus(writer, [], pending, () => false)?.word).toBe('Waiting for approval')
    expect(agentRoleStatus(editor, [], pending, () => false)).toBeNull()
    // A gate without a stage matches on its type and the artefact it decides on.
    const stageless = [gate({ type: 'approval', stageId: null, artifactKey: 'edited' })]
    expect(agentRoleStatus(writer, [], stageless, () => true)).toBeNull()
    expect(agentRoleStatus(editor, [], stageless, () => true)?.word).toBe('Waiting for you')
  })
})

describe('FR-569: the role card', () => {
  afterEach(() => {
    setTheme('light')
  })

  const tailor: AgentRole = {
    ...roleOf(rolesFromDefinitions([definition]), 'tailor'),
    title: 'CV tailor',
    purpose: 'Rewrites the CV for the role.',
    model: 'claude-opus-5-5',
    promptVersion: 'v3',
    tools: [
      { key: 'crm', title: 'CRM lookup', tier: 'read' },
      { key: 'notes', title: 'Save notes', tier: 'write' },
      { key: 'purge', title: 'Purge records', tier: 'destructive' },
    ],
  }

  it('FR569_card: name, purpose, model, prompt version, tools with tier labels, reads, writes, gates and handoffs', () => {
    render(<RoleCard role={tailor} status={{ word: 'Waiting for you', style: 'filled', pulse: false }} />)
    const card = screen.getByRole('article', { name: 'CV tailor' })
    expect(within(card).getByRole('heading', { level: 3, name: 'CV tailor' })).toBeInTheDocument()
    expect(card).toHaveTextContent('Rewrites the CV for the role.')
    expect(card).toHaveTextContent(/Model\s*claude-opus-5-5/)
    expect(card).toHaveTextContent(/Prompt version\s*v3/)
    expect(card).toHaveTextContent(/Reads\s*Research notes, Base CV/)
    expect(card).toHaveTextContent(/Writes\s*Tailored CV/)
    expect(card).toHaveTextContent(/Checked by\s*Cv approval/)
    expect(card).toHaveTextContent(/Hands off to\s*Critic, Advocate/)
    const chips = within(within(card).getByRole('list', { name: 'CV tailor tools' })).getAllByTestId('tool-chip')
    // Colour is never the only signal: each tier has its label.
    expect(chips.map((c) => c.textContent)).toEqual(['CRM lookup·Read', 'Save notes·Write', 'Purge records·Destructive'])
    expect(within(card).getByText('Waiting for you')).toBeInTheDocument()
  })

  it('FR569_card_gaps: rows the API returned nothing for are left out; an agent with no tools says so', () => {
    const { rerender } = render(<RoleCard role={{ ...tailor, model: null, promptVersion: null, purpose: null, tools: null }} />)
    const card = screen.getByRole('article', { name: 'CV tailor' })
    expect(card).not.toHaveTextContent('Model')
    expect(card).not.toHaveTextContent('Prompt version')
    expect(card).not.toHaveTextContent('Tools')
    rerender(<RoleCard role={{ ...tailor, tools: [] }} />)
    expect(screen.getByText('No tools')).toBeInTheDocument()
  })

  it.each(THEMES)('FR569_card_a11y: no axe violations in the %s theme', async (theme) => {
    setTheme(theme)
    const { container } = render(<RoleCard role={tailor} status={{ word: 'Working', style: 'info', pulse: true }} />)
    expect(await axeViolations(container)).toEqual([])
  })
})
