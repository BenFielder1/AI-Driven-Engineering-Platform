import type { DefinitionGraph, GraphEdge, GraphNode } from '../api/types'

/**
 * FR-450 (§4.106 "Layout is deterministic (layered, left to right)"): places a FR-449 definition graph for drawing. Pure:
 * the same graph always gives the same positions, so a run's graph never jumps when its state changes.
 *
 * - Top-level nodes (those not inside a group) are layered by the longest path from the start over `success` and
 *   `follow_up` edges (a group's members count as their group). Nodes no forward edge reaches are an end (placed with the
 *   completed end) or a start (layer 0). Back edges (reject, veto, route, invalid) never move a node.
 * - Within a layer, nodes are ordered by the mean position of their predecessors, ties by graph order; each layer is
 *   centred on the tallest one.
 * - A group node (parallel, fan-out, variants, map, conversation) is a container: a header for its own stage, then one
 *   lane per branch with the branch's members left to right (groups nest).
 * - Edges from a group node into its own members are implied by the container and not drawn.
 */

export const NODE_WIDTH = 208
export const NODE_HEIGHT = 84
export const END_WIDTH = 152
export const END_HEIGHT = 52
export const GAP_X = 72
export const GAP_Y = 32
export const GROUP_PADDING = 12
export const GROUP_HEADER = 92
export const LANE_LABEL = 22
export const LANE_GAP = 8
export const MEMBER_GAP = 24

export interface LaneBox {
  id: string
  label: string
  /** Relative to the group's top-left corner. */
  x: number
  y: number
  width: number
  height: number
}

export interface LaidOutNode {
  id: string
  node: GraphNode
  /** Relative to the parent group, or absolute for a top-level node. */
  x: number
  y: number
  width: number
  height: number
  parentId: string | null
  /** A group's branch lanes (empty for other nodes). */
  lanes: LaneBox[]
  /** The top-level layer (column) the node, or its outermost group, sits in. */
  layer: number
}

export interface LaidOutEdge {
  id: string
  source: string
  target: string
  kind: GraphEdge['kind']
  edge: GraphEdge
}

export interface GraphLayout {
  /** Parents before their members (the order a flow renderer needs). */
  nodes: LaidOutNode[]
  edges: LaidOutEdge[]
  /** Node ids in reading order: layer by layer, top to bottom, each group followed by its members lane by lane. */
  order: string[]
  width: number
  height: number
}

const FORWARD: ReadonlySet<GraphEdge['kind']> = new Set(['success', 'follow_up'])

interface Size {
  width: number
  height: number
}

export function layoutGraph(graph: DefinitionGraph): GraphLayout {
  const byId = new Map(graph.nodes.map((n) => [n.id, n]))
  const index = new Map(graph.nodes.map((n, i) => [n.id, i]))
  const groups = new Map(graph.groups.map((g) => [g.id, g]))
  const parentOf = (n: GraphNode): string | null =>
    n.groupId && n.groupId !== n.id && byId.has(n.groupId) && groups.has(n.groupId) ? n.groupId : null

  /** The outermost group holding `id` (or `id` itself), guarding against a malformed cycle of group ids. */
  const topOf = (id: string): string => {
    let current = id
    const seen = new Set<string>()
    for (;;) {
      const node = byId.get(current)
      const parent = node ? parentOf(node) : null
      if (parent === null || seen.has(parent)) {
        return current
      }
      seen.add(current)
      current = parent
    }
  }

  const childrenOf = (groupId: string) => graph.nodes.filter((n) => parentOf(n) === groupId && topOf(n.id) !== n.id)
  const isGroup = (n: GraphNode) => groups.has(n.id) && childrenOf(n.id).length > 0

  // Sizes, bottom-up (memoised; members laid out in their branch's order).
  const sizes = new Map<string, Size>()
  const laneBoxes = new Map<string, LaneBox[]>()
  const laneMembers = new Map<string, GraphNode[][]>()
  const memberPositions = new Map<string, { x: number; y: number }>()
  const sizeOf = (n: GraphNode, depth = 0): Size => {
    const known = sizes.get(n.id)
    if (known) {
      return known
    }
    let size: Size
    if (n.kind === 'end') {
      size = { width: END_WIDTH, height: END_HEIGHT }
    } else if (isGroup(n) && depth < 16) {
      size = groupSize(n, depth)
    } else {
      size = { width: NODE_WIDTH, height: NODE_HEIGHT }
    }
    sizes.set(n.id, size)
    return size
  }

  const groupSize = (n: GraphNode, depth: number): Size => {
    const children = childrenOf(n.id)
    const group = groups.get(n.id)
    // Each branch's members in the branch's order; members no branch names get a lane of their own at the end.
    const lanes: { id: string; label: string; members: GraphNode[] }[] = (group?.branches ?? []).map((b) => ({
      id: b.id,
      label: b.label,
      members: b.nodeIds.flatMap((id) => children.filter((c) => c.id === id)),
    }))
    const placed = new Set(lanes.flatMap((l) => l.members.map((m) => m.id)))
    for (const child of children.filter((c) => !placed.has(c.id))) {
      lanes.push({ id: child.branch ?? child.id, label: child.title, members: [child] })
    }
    const measured = lanes.map((lane) => {
      const memberSizes = lane.members.map((m) => sizeOf(m, depth + 1))
      return {
        lane,
        memberSizes,
        width: memberSizes.reduce((w, s) => w + s.width, 0) + MEMBER_GAP * Math.max(0, memberSizes.length - 1),
        height: LANE_LABEL + Math.max(0, ...memberSizes.map((s) => s.height)),
      }
    })
    const innerWidth = Math.max(NODE_WIDTH, ...measured.map((m) => m.width))
    const boxes: LaneBox[] = []
    let y = GROUP_HEADER
    for (const m of measured) {
      boxes.push({ id: m.lane.id, label: m.lane.label, x: GROUP_PADDING, y, width: innerWidth, height: m.height })
      let x = GROUP_PADDING
      m.lane.members.forEach((member, i) => {
        memberPositions.set(member.id, { x, y: y + LANE_LABEL })
        x += (m.memberSizes[i]?.width ?? 0) + MEMBER_GAP
      })
      y += m.height + LANE_GAP
    }
    laneBoxes.set(n.id, boxes)
    laneMembers.set(n.id, measured.map((m) => m.lane.members))
    const height = (measured.length > 0 ? y - LANE_GAP : y) + GROUP_PADDING
    return { width: innerWidth + 2 * GROUP_PADDING, height }
  }

  const units = graph.nodes.filter((n) => topOf(n.id) === n.id)
  for (const unit of units) {
    sizeOf(unit)
  }

  // Forward edges between top-level units (deduplicated, no self loops).
  const preds = new Map<string, string[]>(units.map((u) => [u.id, []]))
  const succs = new Map<string, string[]>(units.map((u) => [u.id, []]))
  for (const edge of graph.edges) {
    if (!FORWARD.has(edge.kind) || !byId.has(edge.source) || !byId.has(edge.target)) {
      continue
    }
    const from = topOf(edge.source)
    const to = topOf(edge.target)
    if (from !== to && !(succs.get(from) ?? []).includes(to)) {
      succs.get(from)?.push(to)
      preds.get(to)?.push(from)
    }
  }

  const layers = assignLayers(units, preds, succs, index)
  const reached = new Set(units.filter((u) => (preds.get(u.id)?.length ?? 0) > 0).map((u) => u.id))
  const completedEnds = units.filter((u) => u.kind === 'end' && u.endStatus === 'completed' && reached.has(u.id))
  const endLayer = Math.max(0, ...(completedEnds.length > 0 ? completedEnds : units).map((u) => layers.get(u.id) ?? 0))
  for (const unit of units) {
    if (unit.kind === 'end' && !reached.has(unit.id)) {
      layers.set(unit.id, endLayer)
    }
  }

  // Columns in layer order; rows by the mean row of already-placed predecessors, ties by graph order.
  const layerCount = Math.max(0, ...units.map((u) => layers.get(u.id) ?? 0)) + 1
  const columns: GraphNode[][] = Array.from({ length: layerCount }, () => [])
  const row = new Map<string, number>()
  for (const unit of units) {
    columns[layers.get(unit.id) ?? 0]?.push(unit)
  }
  for (const column of columns) {
    const key = (u: GraphNode) => {
      const placed = (preds.get(u.id) ?? []).flatMap((p) => (row.has(p) ? [row.get(p) ?? 0] : []))
      return placed.length > 0 ? placed.reduce((a, b) => a + b, 0) / placed.length : (index.get(u.id) ?? 0)
    }
    const keys = new Map(column.map((u) => [u.id, key(u)]))
    column.sort((a, b) => (keys.get(a.id) ?? 0) - (keys.get(b.id) ?? 0) || (index.get(a.id) ?? 0) - (index.get(b.id) ?? 0))
    column.forEach((u, i) => row.set(u.id, i))
  }

  const size = (id: string): Size => sizes.get(id) ?? { width: NODE_WIDTH, height: NODE_HEIGHT }
  const columnWidths = columns.map((c) => Math.max(0, ...c.map((u) => size(u.id).width)))
  const columnHeights = columns.map((c) => c.reduce((h, u) => h + size(u.id).height, 0) + GAP_Y * Math.max(0, c.length - 1))
  const height = Math.max(0, ...columnHeights)

  const laidOut: LaidOutNode[] = []
  const order: string[] = []
  const emit = (n: GraphNode, x: number, y: number, parentId: string | null, layer: number) => {
    const s = size(n.id)
    laidOut.push({ id: n.id, node: n, x: Math.round(x), y: Math.round(y), width: s.width, height: s.height, parentId, lanes: laneBoxes.get(n.id) ?? [], layer })
    order.push(n.id)
    for (const child of (laneMembers.get(n.id) ?? []).flat()) {
      const pos = memberPositions.get(child.id)
      if (pos && !order.includes(child.id)) {
        emit(child, pos.x, pos.y, n.id, layer)
      }
    }
  }

  let x = 0
  columns.forEach((column, layer) => {
    let y = (height - (columnHeights[layer] ?? 0)) / 2
    for (const unit of column) {
      const s = size(unit.id)
      emit(unit, x + ((columnWidths[layer] ?? 0) - s.width) / 2, y, null, layer)
      y += s.height + GAP_Y
    }
    x += (columnWidths[layer] ?? 0) + GAP_X
  })

  const edges: LaidOutEdge[] = graph.edges
    .filter((e) => byId.has(e.source) && byId.has(e.target))
    // A group's own edges into its members are drawn by the container.
    .filter((e) => !(e.kind === 'success' && byId.get(e.target)?.groupId === e.source && e.source !== e.target))
    .map((e) => ({ id: e.id, source: e.source, target: e.target, kind: e.kind, edge: e }))

  return { nodes: laidOut, edges, order, width: Math.max(0, x - GAP_X), height }
}

/**
 * Longest-path layers over the forward edges (Kahn's algorithm in graph order). A forward cycle, which a valid
 * definition doesn't have, is broken at its earliest node so the layout still terminates.
 */
function assignLayers(
  units: readonly GraphNode[],
  preds: ReadonlyMap<string, readonly string[]>,
  succs: ReadonlyMap<string, readonly string[]>,
  index: ReadonlyMap<string, number>,
): Map<string, number> {
  const layer = new Map<string, number>(units.map((u) => [u.id, 0]))
  const remaining = new Map(units.map((u) => [u.id, preds.get(u.id)?.length ?? 0]))
  const done = new Set<string>()
  const byOrder = [...units].sort((a, b) => (index.get(a.id) ?? 0) - (index.get(b.id) ?? 0))
  while (done.size < units.length) {
    const ready = byOrder.find((u) => !done.has(u.id) && (remaining.get(u.id) ?? 0) === 0) ?? byOrder.find((u) => !done.has(u.id))
    if (!ready) {
      break
    }
    done.add(ready.id)
    for (const next of succs.get(ready.id) ?? []) {
      if (done.has(next)) {
        continue
      }
      layer.set(next, Math.max(layer.get(next) ?? 0, (layer.get(ready.id) ?? 0) + 1))
      remaining.set(next, (remaining.get(next) ?? 1) - 1)
    }
  }
  return layer
}
