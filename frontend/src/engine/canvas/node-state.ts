import type { CSSProperties } from 'react'

import { badgeToneOf, type BadgeTone } from '../../components/ui/badge'
import { gateStatus, stageStatus, type GateStatus, type GraphNodeStatus, type Status } from '../../lib/status'
import type { DefinitionGraph, GraphEdge, GraphNode, PipelineRun, RunGate, RunStage } from '../api/types'
import { humanise } from '../format'
import type { GraphLayout } from './graph-layout'

/** FR-450: the states a node of the run graph shows (the stage table's states and words, plus failed and vetoed from the run). */
export type NodeRunState = GraphNodeStatus

const nodeStates = ['pending', 'active', 'completed', 'failed', 'vetoed', 'skipped'] as const satisfies readonly NodeRunState[]

/** FR-565: each node state's §4.127 word and tone (from src/lib/status.ts). */
export const nodeStateLabels: Record<NodeRunState, string> = Object.fromEntries(
  nodeStates.map((s) => [s, stageStatus(s).word]),
) as Record<NodeRunState, string>

export const nodeStateTones: Record<NodeRunState, BadgeTone> = Object.fromEntries(
  nodeStates.map((s) => [s, badgeToneOf(stageStatus(s).style)]),
) as Record<NodeRunState, BadgeTone>

/** FR-565: whether a node state pulses (Running). */
export const nodeStatePulses = (state: NodeRunState) => stageStatus(state).pulse

/**
 * One node's run data: its state, how often its stage was entered, and the title of its pending gate. FR-556, FR-565:
 * `gate` is the stage's gate in this run (the pending one, else the latest), with whether the viewer can decide it;
 * absent when the run has no gate on the stage.
 */
export interface NodeRunData {
  state: NodeRunState
  iterations: number
  pendingGate: string | null
  gate?: { title: string; status: GateStatus; canAct: boolean }
}

export interface RunData {
  run: PipelineRun
  stages: readonly RunStage[]
  gates: readonly RunGate[]
  /** FR-565 "can act": the viewer may decide this gate on this page (default: no one can). */
  canAct?: (gate: RunGate) => boolean
}

/** FR-556, FR-565: a node's gate state as the §4.127 word and style ("Waiting for you" only when the viewer can act). */
export const nodeGateStatus = (gate: NonNullable<NodeRunData['gate']>): Status => gateStatus(gate.status, gate.status === 'pending' && gate.canAct)

/**
 * FR-450: each node's state from the run, its stages and its gates (the queries the stage table reads, so both show the
 * same data and live updates reach both). A stage's members share its state. Failed: the run failed in that stage.
 * Vetoed: the run completed in a stage whose only way to the completed end is a veto edge. An end node is completed
 * (or failed) when the run finished with its status. A pending gate shows on the stage it guards, not on its members.
 */
export function nodeRunData(graph: DefinitionGraph, data: RunData): Map<string, NodeRunData> {
  const stages = new Map(data.stages.map((s) => [s.id, s]))
  const { run } = data
  const result = new Map<string, NodeRunData>()
  for (const node of graph.nodes) {
    if (node.kind === 'end') {
      const reached =
        (node.endStatus === 'completed' && run.status === 'completed') || (node.endStatus === 'failed' && run.status === 'failed')
      result.set(node.id, { state: reached ? (node.endStatus === 'failed' ? 'failed' : 'completed') : 'pending', iterations: 0, pendingGate: null })
      continue
    }
    const stageId = node.stageId ?? node.id
    const stage = stages.get(stageId)
    const member = node.groupId != null && node.stageId === node.groupId
    const pending = member ? undefined : data.gates.find((g) => g.status === 'pending' && g.stageId === stageId)
    const latest = member
      ? undefined
      : (pending ?? [...data.gates].filter((g) => g.stageId === stageId).sort((a, b) => b.createdAt.localeCompare(a.createdAt))[0])
    result.set(node.id, {
      state: stateOf(graph, node, stage, run),
      iterations: stage?.iterations ?? 0,
      pendingGate: pending ? pending.title || humanise(pending.type) : null,
      ...(latest
        ? { gate: { title: latest.title || humanise(latest.type), status: latest.status, canAct: data.canAct?.(latest) ?? false } }
        : {}),
    })
  }
  return result
}

function stateOf(graph: DefinitionGraph, node: GraphNode, stage: RunStage | undefined, run: PipelineRun): NodeRunState {
  const stageId = node.stageId ?? node.id
  const current = run.currentStage === stageId
  if (current && run.status === 'failed') {
    return 'failed'
  }
  if (current && run.status === 'completed' && endedByVeto(graph, stageId)) {
    return 'vetoed'
  }
  switch (stage?.state) {
    case 'active':
      return 'active'
    case 'completed':
      return 'completed'
    case 'skipped':
      return 'skipped'
    default:
      return 'pending'
  }
}

/** Whether a run completing in `stageId` got there through a veto: the stage has a veto edge to an end and no success edge to one. */
function endedByVeto(graph: DefinitionGraph, stageId: string): boolean {
  const ends = new Set(graph.nodes.filter((n) => n.kind === 'end').map((n) => n.id))
  const from = new Set(graph.nodes.filter((n) => (n.stageId ?? n.id) === stageId).map((n) => n.id))
  const out = (kind: GraphEdge['kind']) => graph.edges.some((e) => e.kind === kind && from.has(e.source) && ends.has(e.target))
  return out('veto') && !out('success')
}

const edgeKindLabels: Record<GraphEdge['kind'], string | null> = {
  success: null,
  reject: 'Rejected',
  veto: 'Veto',
  route: 'Route',
  invalid: 'Invalid',
  follow_up: 'Follow-up',
}

/** An edge's caption: its kind (forward edges have none), label and iteration cap ("Route · Review cycle · up to 3"). */
export function edgeCaption(edge: GraphEdge): string | null {
  const cap =
    edge.maxIterations != null
      ? `up to ${String(edge.maxIterations)}`
      : edge.maxIterationsSetting
        ? `up to the ${humanise(edge.maxIterationsSetting).toLowerCase()} setting`
        : null
  const label = edge.label && edge.label !== 'vetoed' && edge.label !== 'fail' ? edge.label : null
  const parts = [edgeKindLabels[edge.kind], label, cap].filter((p): p is string => Boolean(p))
  return parts.length > 0 ? parts.join(' · ') : null
}

/** Edge colours by kind, from the design tokens (so they follow the light and dark themes). */
export const edgeColours: Record<GraphEdge['kind'], string> = {
  success: 'var(--color-muted-foreground)',
  follow_up: 'var(--color-muted-foreground)',
  route: 'var(--color-primary)',
  reject: 'var(--color-warning)',
  veto: 'var(--color-destructive)',
  invalid: 'var(--color-destructive)',
}

/** How an edge is drawn: forward edges solid, follow-ups dashed, back and failure edges dotted, all in their kind's colour. */
export function edgeStyle(kind: GraphEdge['kind']): CSSProperties {
  const dash = kind === 'follow_up' ? '6 4' : kind === 'success' ? undefined : '2 3'
  return { stroke: edgeColours[kind], strokeWidth: 1.5, ...(dash ? { strokeDasharray: dash } : {}) }
}

/** FR-622: whether a node is a stage bound to an official built-in (a locked part). */
export const isBuiltInNode = (node: GraphNode, builtIns: ReadonlySet<string>) => node.kind === 'handler' && !!node.handler && builtIns.has(node.handler)

/** What a node is, for its second line: the agent or handler (FR-622: a built-in's says so), a gate, a group's kind or an end. */
export function nodeKindText(node: GraphNode, builtIns: ReadonlySet<string> = new Set()): string {
  switch (node.kind) {
    case 'agent':
      return node.agent ? `Agent · ${node.agent}` : 'Agent'
    case 'handler':
      if (isBuiltInNode(node, builtIns)) {
        return `Built into Tevrin · ${node.handler ?? ''}`
      }
      return node.handler ? `Handler · ${node.handler}` : 'Handler'
    case 'gate':
      return 'Approval'
    case 'end':
      return node.endStatus === 'failed' ? 'Run fails' : 'Run completes'
    case 'fan_out':
      return 'Fan-out'
    default:
      return humanise(node.kind)
  }
}

/**
 * FR-556: the gate on an edge: a forward edge (success or follow-up) into a stage with an entry gate is drawn with a gap,
 * and names the gate and, in a run, its §4.127 state. Null for other edges.
 */
export function edgeGate(
  edge: Pick<GraphEdge, 'kind' | 'target'>,
  nodes: ReadonlyMap<string, GraphNode>,
  runData: ReadonlyMap<string, NodeRunData> | null,
): { name: string; status: Status | null } | null {
  const target = nodes.get(edge.target)
  if (!target?.gate || (edge.kind !== 'success' && edge.kind !== 'follow_up')) {
    return null
  }
  const gate = runData?.get(target.id)?.gate
  return gate ? { name: gate.title, status: nodeGateStatus(gate) } : { name: humanise(target.gate.type), status: null }
}

/** The gate badge text of a node that guards one ("Gate: Spec approval"). */
export const gateText = (node: GraphNode) => (node.gate ? `Gate: ${humanise(node.gate.type)}` : null)

/** One row of the list alternative: a node in reading order, with its depth inside groups and its lane's label. */
export interface OutlineRow {
  node: GraphNode
  depth: number
  lane: string | null
}

/** FR-450: the layout's reading order as rows (each group's members indented under it, with their lane's label). */
export function outlineRows(layout: GraphLayout): OutlineRow[] {
  const byId = new Map(layout.nodes.map((n) => [n.id, n]))
  const depth = (id: string): number => {
    let d = 0
    let parent = byId.get(id)?.parentId ?? null
    while (parent !== null && d < 16) {
      d += 1
      parent = byId.get(parent)?.parentId ?? null
    }
    return d
  }
  return layout.order.flatMap((id) => {
    const laid = byId.get(id)
    if (!laid) {
      return []
    }
    const parent = laid.parentId ? byId.get(laid.parentId) : undefined
    const lane = parent?.lanes.find((l) => laid.y >= l.y && laid.y < l.y + l.height)
    return [{ node: laid.node, depth: depth(id), lane: lane && lane.label !== laid.node.title ? lane.label : null }]
  })
}
