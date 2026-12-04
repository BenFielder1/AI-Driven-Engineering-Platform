import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'

type Definition = Schemas['PipelineDefinitionDto']
type Stage = Schemas['PipelineStageDefinitionDto']
type Graph = Schemas['DefinitionGraphDto']
type GraphNode = Schemas['DefinitionGraphNodeDto']
type GraphEdge = Schemas['DefinitionGraphEdgeDto']
type GraphGroup = Schemas['DefinitionGraphGroupDto']
type EdgeKind = GraphEdge['kind']

const edgeKindOrder: readonly EdgeKind[] = ['success', 'reject', 'veto', 'route', 'invalid', 'follow_up']

const words = (key: string) => {
  const w = key.replace(/[_.-]+/g, ' ').trim()
  return w ? w.charAt(0).toUpperCase() + w.slice(1) : key
}

/**
 * FR-449: the mock of `DefinitionGraph.From` over the definition DTO the mocks already serve (backend
 * Tevrin.Engine.Domain/Graph/DefinitionGraphBuilder.cs): the same node, edge and group rules, as far as the DTO carries
 * them (`on_invalid: then: fail` isn't in the DTO, so mocks have no `invalid` edges; a map has no `reduce` member).
 */
export function graphFromDefinition(definition: Definition): Graph {
  const nodes: GraphNode[] = []
  const edges: GraphEdge[] = []
  const groups: GraphGroup[] = []
  const allStages = (stages: readonly Stage[]): Stage[] => stages.flatMap((s) => [s, ...(s.branches ?? []).flatMap((b) => allStages(b.stages))])
  const stageIds = new Set(allStages(definition.stages).map((s) => s.id))
  const completedStatus = definition.statuses.find((s) => s.generic === 'completed')?.name ?? 'completed'
  let completedEnd = completedStatus
  while (stageIds.has(completedEnd)) {
    completedEnd = `end_${completedEnd}`
  }
  const followUpStages = new Set((definition.followUps ?? []).map((f) => f.stage))
  const successorOf = (s: Stage) => s.transitions.find((t) => t.kind === 'on_success' || t.kind === 'next')?.to ?? null

  const kindOf = (s: Stage): GraphNode['kind'] =>
    s.branches ? 'parallel' : s.map ? 'map' : s.conversation ? 'conversation' : s.variants ? 'variants' : s.fanOut ? 'fan_out' : s.kind === 'agent' ? 'agent' : s.kind === 'code' ? 'handler' : s.gate ? 'gate' : 'manual'

  const member = (s: Stage, name: string, title: string, agent: string | null, handler: string | null, branch: string) => {
    const id = `${s.id}/${name}`
    nodes.push({ id, kind: handler ? 'handler' : 'agent', title, stageId: s.id, groupId: s.id, branch, status: s.status, isStart: false, isFollowUp: followUpStages.has(s.id), agent: handler ? null : agent, handler, gate: null })
    return id
  }

  const addStage = (s: Stage, group: string | null, branch: string | null) => {
    nodes.push({
      id: s.id,
      kind: kindOf(s),
      title: s.title || words(s.id),
      stageId: s.id,
      groupId: group,
      branch,
      status: s.status,
      isStart: definition.start.includes(s.id),
      isFollowUp: followUpStages.has(s.id),
      agent: s.agentKey,
      handler: null,
      gate: s.gate,
    })
    if (s.branches) {
      groups.push({
        id: s.id,
        kind: 'parallel',
        branches: s.branches.map((b) => {
          b.stages.forEach((m) => {
            addStage(m, s.id, b.id)
          })
          return { id: b.id, label: b.stages[0] ? b.stages[0].title || words(b.stages[0].id) : b.id, nodeIds: b.stages.map((m) => m.id) }
        }),
      })
    } else if (s.map) {
      const label = `Each item of ${s.map.over}`
      groups.push({ id: s.id, kind: 'map', branches: [{ id: 'items', label, nodeIds: [member(s, 'items', label, s.map.agent, s.map.handler, 'items')] }] })
    } else if (s.conversation) {
      groups.push({
        id: s.id,
        kind: 'conversation',
        branches: s.conversation.participants.map((p) => ({ id: p.role, label: words(p.role), nodeIds: [member(s, p.role, words(p.role), p.agent, null, p.role)] })),
      })
    } else if (s.variants || s.fanOut) {
      const labels = s.variants
        ? s.variants.labels
        : s.fanOut && s.fanOut.agents.length > 0
          ? s.fanOut.agents
          : Array.from({ length: s.fanOut?.count ?? 0 }, (_, i) => `s${String(i + 1)}`)
      const title = (l: string) => (s.variants ? `Variant ${l}` : s.fanOut && s.fanOut.agents.length > 0 ? words(l) : `Sample ${l}`)
      const agentOf = (l: string) => (s.fanOut && s.fanOut.agents.length > 0 ? l : s.agentKey)
      groups.push({
        id: s.id,
        kind: s.variants ? 'variants' : 'fan_out',
        branches: labels.map((l) => ({ id: l, label: title(l), nodeIds: [member(s, l, title(l), agentOf(l), null, l)] })),
        selection: s.variants ? (s.variants.selectAgent ?? 'gate') : null,
      })
    }
  }

  const edge = (source: string, target: string, kind: EdgeKind, extra: Partial<GraphEdge> = {}) => {
    edges.push({ id: `${source}->${target}:${kind}`, source, target, kind, label: null, maxIterations: null, maxIterationsSetting: null, ...extra })
  }

  const wire = (s: Stage, successor: string | null) => {
    const group = groups.find((g) => g.id === s.id)
    if (s.branches) {
      for (const b of s.branches.filter((x) => x.stages.length > 0)) {
        edge(s.id, b.stages[0]?.id ?? '', 'success')
        b.stages.forEach((m, j) => {
          wire(m, b.stages[j + 1]?.id ?? successor)
        })
      }
    } else if (group && group.kind !== 'conversation') {
      for (const b of group.branches) {
        edge(s.id, b.nodeIds[0] ?? '', 'success')
        b.nodeIds.slice(1).forEach((id, j) => {
          edge(b.nodeIds[j] ?? '', id, 'success')
        })
        if (successor) {
          edge(b.nodeIds[b.nodeIds.length - 1] ?? '', successor, 'success')
        }
      }
    } else if (successor) {
      edge(s.id, successor, 'success')
    }
    for (const t of s.transitions) {
      if (t.kind === 'on_reject') {
        edge(s.id, t.to, 'reject', { maxIterations: t.maxIterations, maxIterationsSetting: t.maxIterationsSetting })
      } else if (t.kind === 'loop') {
        edge(s.id, t.to, 'route', { label: t.title ?? `Loop to ${t.to}`, maxIterations: t.maxIterations, maxIterationsSetting: t.maxIterationsSetting })
      }
    }
    if (s.onVetoTo) {
      edge(s.id, s.onVetoTo, 'veto')
    } else if (s.veto) {
      edge(s.id, completedEnd, 'veto', { label: 'vetoed' })
    }
    for (const r of s.routes ?? []) {
      edge(s.id, r, 'route')
    }
  }

  definition.stages.forEach((s) => {
    addStage(s, null, null)
  })
  definition.stages.forEach((s) => {
    wire(s, followUpStages.has(s.id) ? null : (successorOf(s) ?? completedEnd))
  })
  for (const f of definition.followUps ?? []) {
    const label = f.every ? (f.for ? `every ${f.every} for ${f.for}` : `every ${f.every}`) : `after ${f.after.join(', ')}`
    edge(completedEnd, f.stage, 'follow_up', { label })
  }
  nodes.push({ id: completedEnd, kind: 'end', title: words(completedStatus), stageId: null, groupId: null, branch: null, status: completedStatus, endStatus: 'completed', isStart: false, isFollowUp: false, agent: null, handler: null, gate: null })

  const index = new Map(nodes.map((n, i) => [n.id, i]))
  const seen = new Set<string>()
  const sorted = edges
    .filter((e) => index.has(e.source) && index.has(e.target) && !seen.has(e.id) && Boolean(seen.add(e.id)))
    .sort(
      (a, b) =>
        (index.get(a.source) ?? 0) - (index.get(b.source) ?? 0) ||
        edgeKindOrder.indexOf(a.kind) - edgeKindOrder.indexOf(b.kind) ||
        (index.get(a.target) ?? 0) - (index.get(b.target) ?? 0),
    )
  return { nodes, edges: sorted, groups }
}

/** Graphs a test pins for a hash (e.g. the `forecast` graph with its `invalid` edge), ahead of the derived one. */
const pinnedGraphs = new Map<string, Graph>()

export function pinDefinitionGraph(pipelineId: string, hash: string, graph: Graph) {
  pinnedGraphs.set(`${pipelineId}@${hash}`, graph)
}

export function resetPipelineGraphs() {
  pinnedGraphs.clear()
}

export const pipelineGraphHandlers = [
  // FR-449: GET /graph, built from whatever definition the mocks serve for that hash (so its 401 and 404 are the same).
  http.get('*/api/pipelines/:pipelineId/definitions/:hash/graph', async ({ request, params }) => {
    const pipelineId = String(params.pipelineId)
    const hash = String(params.hash)
    // The same query (FR-466: `projectId` reads a user pack's draft definitions).
    const definitionUrl = new URL(`/api/pipelines/${encodeURIComponent(pipelineId)}/definitions/${encodeURIComponent(hash)}`, request.url)
    definitionUrl.search = new URL(request.url).search
    const response = await fetch(definitionUrl, {
      headers: request.headers,
    })
    if (!response.ok) {
      return response
    }
    const pinned = pinnedGraphs.get(`${pipelineId}@${hash}`)
    return HttpResponse.json<Graph>(pinned ?? graphFromDefinition((await response.json()) as Definition))
  }),
]
