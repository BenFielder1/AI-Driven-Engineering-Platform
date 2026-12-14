import { render, screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { jobApplicationDefinition } from '../../mocks/handlers/careers'
import { graphFromDefinition } from '../../mocks/handlers/pipeline-graph'
import { NodeContent, nodeLabel } from './node-content'
import { edgeGate, nodeRunData } from './node-state'

type Gate = Schemas['PipelineGateDto']

const graph = graphFromDefinition(jobApplicationDefinition)
const nodes = new Map(graph.nodes.map((n) => [n.id, n]))
const run = {
  id: 'r1',
  projectId: 'p1',
  pipelineId: 'job-application',
  pipelineTitle: 'Job application',
  definitionHash: jobApplicationDefinition.hash,
  hashShort: 'h',
  currentStage: 'review',
  currentStageTitle: 'Review and send it yourself',
  packStatus: 'reviewing',
  status: 'waiting_on_gate',
  checkpoint: 7,
  startedAt: '2026-12-01T10:00:00Z',
  completedAt: null,
  cost: 0,
  inputTokens: 0,
  outputTokens: 0,
  tokens: 0,
  agentRuns: 0,
  pinnedArtifacts: [],
  followUps: [],
  packVersionId: null,
} satisfies Schemas['PipelineRunDto']
const gate: Gate = {
  id: 'g1',
  runId: 'r1',
  projectId: 'p1',
  type: 'application_approval',
  title: 'Application approval',
  stageId: 'review',
  status: 'pending',
  artifactId: null,
  artifactKey: 'application_pack',
  artifactVersion: 1,
  createdAt: '2026-12-01T11:00:00Z',
  decidedAt: null,
  decidedByUserId: null,
  comment: null,
  decision: null,
  targetCheckpoint: null,
  overdue: false,
  payload: {},
  description: null,
  decidedByActor: null,
  decidedByLabel: null,
} as Gate

const intoReview = graph.edges.find((e) => e.target === 'review' && e.kind === 'success')
const reviewToTailor = graph.edges.find((e) => e.source === 'review' && e.kind === 'reject')

describe('FR-556: the gate as a gap in the run graph', () => {
  it('FR556_gated_edge: a forward edge into a gated stage carries the gate; other edges don\'t', () => {
    if (!intoReview || !reviewToTailor) {
      throw new Error('the job-application graph has no edge into review')
    }
    // Definition graph (no run): the gate's name, no state.
    expect(edgeGate(intoReview, nodes, null)).toEqual({ name: 'Application approval', status: null })
    // A back edge out of the gate isn't drawn with a gap.
    expect(edgeGate(reviewToTailor, nodes, null)).toBeNull()
    expect(edgeGate(graph.edges.find((e) => e.target === 'tailor' && e.kind === 'success') ?? intoReview, nodes, null)).toBeNull()
  })

  it('FR556_gate_state_follows_can_act: "Waiting for you" (filled) only for a viewer who can decide it', () => {
    if (!intoReview) {
      throw new Error('no edge')
    }
    const stages: Schemas['PipelineStageDto'][] = [{ runId: 'r1', id: 'review', title: 'Review', state: 'active', iterations: 1, enteredAt: null, exitedAt: null, durationMs: null }]
    const owner = nodeRunData(graph, { run, stages, gates: [gate], canAct: () => true })
    expect(edgeGate(intoReview, nodes, owner)?.status).toEqual({ word: 'Waiting for you', style: 'filled', pulse: false })
    const viewer = nodeRunData(graph, { run, stages, gates: [gate] })
    expect(edgeGate(intoReview, nodes, viewer)?.status).toEqual({ word: 'Waiting for approval', style: 'neutral', pulse: false })
    const approved = nodeRunData(graph, { run, stages, gates: [{ ...gate, status: 'approved' }], canAct: () => true })
    expect(edgeGate(intoReview, nodes, approved)?.status?.word).toBe('Approved')

    // The node (graph and list alike) names the gate with the same word, and its accessible name says it.
    const review = nodes.get('review')
    if (!review) {
      throw new Error('no review node')
    }
    expect(nodeLabel(review, owner.get('review') ?? null)).toMatch(/gate Application approval: Waiting for you$/)
    render(<NodeContent node={review} data={viewer.get('review') ?? null} />)
    const badge = screen.getByTestId('node-gate')
    expect(badge).toHaveTextContent('Gate: Application approval')
    expect(within(badge).getByText('Waiting for approval')).toHaveAttribute('data-tone', 'neutral')
  })
})
