import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { fixtureReviewDefinition } from '../../mocks/handlers/pipeline-definitions'
import { graphFromDefinition } from '../../mocks/handlers/pipeline-graph'
import { forecastGraph } from '../../mocks/handlers/pipeline-graph-fixtures'
import { GAP_X, layoutGraph, NODE_WIDTH, type GraphLayout } from './graph-layout'
import { edgeCaption, edgeStyle, nodeRunData, outlineRows } from './node-state'

const at = (layout: GraphLayout, id: string) => {
  const node = layout.nodes.find((n) => n.id === id)
  if (!node) {
    throw new Error(`no node ${id}`)
  }
  return node
}

const firstEdge = () => {
  const edge = forecastGraph.edges[0]
  if (!edge) {
    throw new Error('no edge')
  }
  return edge
}

const forecasters = ['forecast/forecaster-base-rate', 'forecast/forecaster-news', 'forecast/forecaster-skeptic']

describe('FR-450: the run graph layout (§4.106: deterministic, layered, left to right)', () => {
  it('FR450_layout_fan_out: forecast is a container with three lanes, one forecaster each, all feeding combine', () => {
    const layout = layoutGraph(forecastGraph)
    const group = at(layout, 'forecast')

    expect(group.lanes.map((l) => l.label)).toEqual(['Forecaster base rate', 'Forecaster news', 'Forecaster skeptic'])
    forecasters.forEach((id, i) => {
      const member = at(layout, id)
      const lane = group.lanes[i]
      expect(member.parentId).toBe('forecast')
      // Inside its own lane, inside the container.
      expect(member.y).toBeGreaterThanOrEqual(lane?.y ?? Infinity)
      expect(member.y + member.height).toBeLessThanOrEqual((lane?.y ?? 0) + (lane?.height ?? 0))
      expect(member.x + member.width).toBeLessThanOrEqual(group.width)
      expect(layout.edges.some((e) => e.source === id && e.target === 'combine' && e.kind === 'success')).toBe(true)
    })
    // The group's own edges into its members are implied by the container.
    expect(layout.edges.filter((e) => e.source === 'forecast' && e.kind === 'success')).toEqual([])
    expect(at(layout, 'combine').layer).toBe(group.layer + 1)
  })

  it('FR450_layout_left_to_right: columns follow the forward flow; the follow-up comes after the completed end', () => {
    const layout = layoutGraph(forecastGraph)
    const order = ['snapshot', 'price', 'news', 'forecast', 'combine', 'brief', 'forecasted', 'resolve']
    const xs = order.map((id) => at(layout, id).x)
    expect([...xs].sort((a, b) => a - b)).toEqual(xs)
    expect(order.map((id) => at(layout, id).layer)).toEqual([0, 1, 2, 3, 4, 5, 6, 7])
    // The failed end (reached only by an invalid edge) sits with the completed end.
    expect(at(layout, 'failed').layer).toBe(at(layout, 'forecasted').layer)
    expect(at(layout, 'failed').y).toBeGreaterThan(at(layout, 'forecasted').y)
  })

  it('FR450_layout_loop: a loop is a route edge back to its target, with its title and cap, and moves no node', () => {
    const layout = layoutGraph(graphFromDefinition(fixtureReviewDefinition))
    const loop = layout.edges.find((e) => e.kind === 'route')
    expect(loop).toMatchObject({ source: 'check', target: 'draft' })
    expect(loop && edgeCaption(loop.edge)).toBe('Route · Loop to draft · up to the redraft cycles setting')
    expect(['draft', 'check', 'summarise', 'published'].map((id) => at(layout, id).x)).toEqual([0, 1, 2, 3].map((i) => i * (NODE_WIDTH + GAP_X)))
  })

  it('FR450_layout_follow_up_and_failure_edges: follow-ups are dashed and captioned; veto and invalid edges are marked', () => {
    const byKind = (kind: Schemas['GraphEdgeKind']) => forecastGraph.edges.find((e) => e.kind === kind)
    const followUp = byKind('follow_up')
    expect(followUp && edgeCaption(followUp)).toBe('Follow-up · every 1d for 400d')
    expect(edgeStyle('follow_up').strokeDasharray).toBe('6 4')
    expect(edgeStyle('success').strokeDasharray).toBeUndefined()
    const veto = byKind('veto')
    const invalid = byKind('invalid')
    expect(veto && edgeCaption(veto)).toBe('Veto')
    expect(invalid && edgeCaption(invalid)).toBe('Invalid')
    expect(edgeCaption(firstEdge())).toBeNull()
  })

  it('FR450_layout_stable: the same graph always gives the same positions and reading order', () => {
    const first = layoutGraph(forecastGraph)
    const again = layoutGraph(structuredClone(forecastGraph))
    expect(again).toEqual(first)
    expect(first.nodes.every((n) => Number.isInteger(n.x) && Number.isInteger(n.y))).toBe(true)
    // Parents come before their members (the order the flow renderer needs).
    for (const n of first.nodes.filter((x) => x.parentId)) {
      expect(first.order.indexOf(n.parentId ?? '')).toBeLessThan(first.order.indexOf(n.id))
    }
    expect(outlineRows(first).map((r) => r.node.id)).toEqual([
      'snapshot',
      'price',
      'news',
      'forecast',
      ...forecasters,
      'combine',
      'brief',
      'forecasted',
      'failed',
      'resolve',
    ])
    expect(outlineRows(first).filter((r) => r.depth === 1)).toHaveLength(3)
  })

  it('FR450_layout_parallel: a parallel group lays each branch\'s stages left to right in its lane', () => {
    const graph: Schemas['DefinitionGraphDto'] = {
      nodes: [
        { id: 'split', kind: 'parallel', title: 'Split', stageId: 'split', isStart: true },
        { id: 'a1', kind: 'agent', title: 'A one', stageId: 'a1', groupId: 'split', branch: 'b1' },
        { id: 'a2', kind: 'agent', title: 'A two', stageId: 'a2', groupId: 'split', branch: 'b1' },
        { id: 'b1', kind: 'agent', title: 'B one', stageId: 'b1', groupId: 'split', branch: 'b2' },
        { id: 'done', kind: 'end', title: 'Done', endStatus: 'completed' },
      ],
      edges: [
        { id: 'split->a1:success', source: 'split', target: 'a1', kind: 'success' },
        { id: 'split->b1:success', source: 'split', target: 'b1', kind: 'success' },
        { id: 'a1->a2:success', source: 'a1', target: 'a2', kind: 'success' },
        { id: 'a2->done:success', source: 'a2', target: 'done', kind: 'success' },
        { id: 'b1->done:success', source: 'b1', target: 'done', kind: 'success' },
      ],
      groups: [{ id: 'split', kind: 'parallel', branches: [{ id: 'b1', label: 'A one', nodeIds: ['a1', 'a2'] }, { id: 'b2', label: 'B one', nodeIds: ['b1'] }] }],
    }
    const layout = layoutGraph(graph)
    expect(at(layout, 'a2').x).toBeGreaterThan(at(layout, 'a1').x)
    expect(at(layout, 'a1').y).toBe(at(layout, 'a2').y)
    expect(at(layout, 'b1').y).toBeGreaterThan(at(layout, 'a1').y)
    expect(at(layout, 'done').layer).toBe(1)
    expect(layout.edges.map((e) => e.id)).toEqual(['a1->a2:success', 'a2->done:success', 'b1->done:success'])
  })
})

const run = (overrides: Partial<Schemas['PipelineRunDto']>): Schemas['PipelineRunDto'] => ({
  id: 'r1',
  projectId: 'p1',
  pipelineId: 'forecast',
  pipelineTitle: 'Forecast',
  definitionHash: 'h',
  hashShort: 'h',
  currentStage: 'forecast',
  currentStageTitle: 'Forecast',
  packStatus: 'forecasting',
  status: 'running',
  checkpoint: 1,
  startedAt: '2026-12-01T10:00:00.000Z',
  completedAt: null,
  cost: 0,
  inputTokens: 0,
  outputTokens: 0,
  tokens: 0,
  agentRuns: 0,
  ...overrides,
})

const stage = (id: string, state: Schemas['PipelineStageDto']['state'], iterations = state === 'pending' ? 0 : 1): Schemas['PipelineStageDto'] => ({
  runId: 'r1',
  id,
  title: id,
  state,
  iterations,
  enteredAt: null,
  exitedAt: null,
  durationMs: null,
})

describe('FR-450: node state from the run', () => {
  const stages = [stage('snapshot', 'completed'), stage('price', 'completed'), stage('news', 'completed', 2), stage('forecast', 'active'), stage('combine', 'pending')]

  it('FR450_state_from_stages: states and entries come from the stage list; members share their stage\'s state', () => {
    const data = nodeRunData(forecastGraph, { run: run({}), stages, gates: [] })
    expect(data.get('news')).toEqual({ state: 'completed', iterations: 2, pendingGate: null })
    expect(data.get('forecast')?.state).toBe('active')
    expect(data.get('forecast/forecaster-news')?.state).toBe('active')
    expect(data.get('combine')?.state).toBe('pending')
    expect(data.get('forecasted')?.state).toBe('pending')
  })

  it('FR450_state_failed_and_vetoed: a failed run fails its current stage; a run completed by a veto marks the stage vetoed', () => {
    expect(nodeRunData(forecastGraph, { run: run({ status: 'failed' }), stages, gates: [] }).get('forecast')?.state).toBe('failed')
    const vetoed = nodeRunData(forecastGraph, { run: run({ status: 'completed', currentStage: 'snapshot' }), stages: [stage('snapshot', 'completed')], gates: [] })
    expect(vetoed.get('snapshot')?.state).toBe('vetoed')
    expect(vetoed.get('forecasted')?.state).toBe('completed')
    // brief → forecasted is a success edge: completing there is not a veto.
    expect(nodeRunData(forecastGraph, { run: run({ status: 'completed', currentStage: 'brief' }), stages: [stage('brief', 'completed')], gates: [] }).get('brief')?.state).toBe('completed')
  })

  it('FR450_state_pending_gate: a pending gate shows on the stage it guards, not on its members', () => {
    const gate = { id: 'g1', runId: 'r1', projectId: 'p1', type: 'forecast_review', title: 'Forecast review', stageId: 'forecast', status: 'pending', artifactId: null, artifactKey: null, artifactVersion: null, createdAt: '2026-12-01T10:00:00.000Z', decidedAt: null, decidedByUserId: null, comment: null, decision: null, targetCheckpoint: null, overdue: false } as Schemas['PipelineGateDto']
    const data = nodeRunData(forecastGraph, { run: run({ status: 'waiting_on_gate' }), stages, gates: [gate] })
    expect(data.get('forecast')?.pendingGate).toBe('Forecast review')
    expect(data.get('forecast/forecaster-news')?.pendingGate).toBeNull()
    const decided = nodeRunData(forecastGraph, { run: run({}), stages, gates: [{ ...gate, status: 'approved' }] })
    expect(decided.get('forecast')?.pendingGate).toBeNull()
  })
})
