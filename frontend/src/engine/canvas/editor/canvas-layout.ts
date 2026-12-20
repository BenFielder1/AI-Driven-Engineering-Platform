import type { DefinitionGraph, GraphNode } from '../../api/types'
import { END_HEIGHT, END_WIDTH, layoutGraph, NODE_HEIGHT, NODE_WIDTH } from '../graph-layout'
import { nodeTitle, type CanvasDocument, type CanvasNode } from './canvas-document'

/** A canvas node's drawn size: the run graph's node and end sizes (FR-450), so both views look alike. */
export const nodeSize = (node: Pick<CanvasNode, 'type'>) =>
  node.type === 'end' ? { width: END_WIDTH, height: END_HEIGHT } : { width: NODE_WIDTH, height: NODE_HEIGHT }

const graphKind: Record<CanvasNode['type'], GraphNode['kind']> = { agent: 'agent', gate: 'gate', flow: 'fan_out', compute: 'handler', fetch: 'handler', render: 'handler', end: 'end' }

/** The document as a FR-449 graph, so the run graph's layout can place it. */
export function documentGraph(doc: CanvasDocument): DefinitionGraph {
  return {
    nodes: doc.nodes.map((n) => ({
      id: n.id,
      kind: graphKind[n.type],
      title: nodeTitle(n),
      stageId: n.type === 'end' ? null : n.id,
      groupId: null,
      endStatus: n.type === 'end' ? (n.data.status ?? 'completed') : null,
    })),
    edges: doc.edges.map((e) => ({ id: e.id, source: e.source, target: e.target, kind: e.kind })),
    groups: [],
  }
}

/**
 * FR-461 auto-layout: the deterministic layered layout of the run graph (§4.106, `layoutGraph`), left to right along
 * the success edges. Returns each node's new top-left position.
 */
export function autoLayout(doc: CanvasDocument): Map<string, { x: number; y: number }> {
  const layout = layoutGraph(documentGraph(doc))
  return new Map(layout.nodes.map((n) => [n.id, { x: Math.round(n.x), y: Math.round(n.y) }]))
}
