import {
  defaultData,
  nextEdgeId,
  nextNodeId,
  type CanvasDocument,
  type CanvasEdgeKind,
  type CanvasNodeData,
  type CanvasNodeType,
} from './canvas-document'

/**
 * FR-461: the canvas editor's state as a pure reducer with undo and redo. Every edit pushes the document it replaces
 * onto `past` (at most `HISTORY_LIMIT`) and clears `future`; a run of edits to the same field of the same node (typing
 * a title) is one step. The selection isn't history: undo and redo keep it when what it names still exists.
 */

export const HISTORY_LIMIT = 100
/** How far a node moves per arrow key (with Shift: `NUDGE_LARGE`). */
export const NUDGE = 20
export const NUDGE_LARGE = 100

export type Selection = { kind: 'node'; id: string } | { kind: 'edge'; id: string } | null

export interface EditorState {
  past: CanvasDocument[]
  present: CanvasDocument
  future: CanvasDocument[]
  selection: Selection
  /** The coalescing key of the last edit (`node:<id>:<field>`), or null. */
  lastKey: string | null
}

export type EditorAction =
  | { type: 'add-node'; nodeType: CanvasNodeType; preset?: CanvasNodeData; position?: { x: number; y: number } }
  | { type: 'move-node'; id: string; position: { x: number; y: number } }
  | { type: 'nudge'; id: string; dx: number; dy: number }
  | { type: 'update-node'; id: string; data: CanvasNodeData; field?: string }
  | { type: 'rename-node'; id: string; newId: string }
  | { type: 'connect'; source: string; target: string; kind: CanvasEdgeKind }
  | { type: 'update-edge'; id: string; kind: CanvasEdgeKind; maxIterations?: number }
  | { type: 'remove'; target: Exclude<Selection, null> }
  | { type: 'layout'; positions: ReadonlyMap<string, { x: number; y: number }> }
  | { type: 'select'; selection: Selection }
  | { type: 'undo' }
  | { type: 'redo' }

export const initialEditorState = (doc: CanvasDocument): EditorState => ({ past: [], present: doc, future: [], selection: null, lastKey: null })

export const canUndo = (s: EditorState) => s.past.length > 0
export const canRedo = (s: EditorState) => s.future.length > 0

/** Where a new node goes: right of `near` (or of the right-most node), moved down past any node already there. */
export function freeSpot(doc: CanvasDocument, near: { x: number; y: number } | null): { x: number; y: number } {
  const start =
    near ?? (doc.nodes.length === 0 ? { x: -280, y: 0 } : doc.nodes.reduce((a, n) => (n.position.x > a.x ? n.position : a), { x: -Infinity, y: 0 }))
  const spot = { x: start.x + 280, y: start.y }
  while (doc.nodes.some((n) => Math.abs(n.position.x - spot.x) < 160 && Math.abs(n.position.y - spot.y) < 100)) {
    spot.y += 120
  }
  return spot
}

/** Whether `selection` names something in `doc`. */
function stillThere(doc: CanvasDocument, selection: Selection): Selection {
  if (!selection) {
    return null
  }
  const found = selection.kind === 'node' ? doc.nodes.some((n) => n.id === selection.id) : doc.edges.some((e) => e.id === selection.id)
  return found ? selection : null
}

/** The document an edit gives, and the selection after it (unchanged when `selection` is undefined). */
interface Edit {
  doc: CanvasDocument
  selection?: Selection
  key?: string | null
}

function edit(doc: CanvasDocument, action: EditorAction, selection: Selection): Edit | null {
  switch (action.type) {
    case 'add-node': {
      const data = defaultData(action.nodeType, action.preset)
      const id = nextNodeId(doc, action.nodeType, data)
      const near = selection?.kind === 'node' ? (doc.nodes.find((n) => n.id === selection.id)?.position ?? null) : null
      const position = action.position ?? freeSpot(doc, near)
      return { doc: { ...doc, nodes: [...doc.nodes, { id, type: action.nodeType, position, data }] }, selection: { kind: 'node', id } }
    }
    case 'move-node':
    case 'nudge': {
      const node = doc.nodes.find((n) => n.id === action.id)
      if (!node) {
        return null
      }
      const position = action.type === 'move-node' ? action.position : { x: node.position.x + action.dx, y: node.position.y + action.dy }
      if (position.x === node.position.x && position.y === node.position.y) {
        return null
      }
      return { doc: { ...doc, nodes: doc.nodes.map((n) => (n.id === action.id ? { ...n, position } : n)) }, key: action.type === 'nudge' ? `nudge:${action.id}` : null }
    }
    case 'update-node':
      if (!doc.nodes.some((n) => n.id === action.id)) {
        return null
      }
      return {
        doc: { ...doc, nodes: doc.nodes.map((n) => (n.id === action.id ? { ...n, data: action.data } : n)) },
        key: action.field ? `node:${action.id}:${action.field}` : null,
      }
    case 'rename-node': {
      if (action.newId === action.id || doc.nodes.some((n) => n.id === action.newId) || !doc.nodes.some((n) => n.id === action.id)) {
        return null
      }
      const swap = (id: string) => (id === action.id ? action.newId : id)
      return {
        doc: {
          ...doc,
          nodes: doc.nodes.map((n) => (n.id === action.id ? { ...n, id: action.newId } : n)),
          edges: doc.edges.map((e) => ({ ...e, source: swap(e.source), target: swap(e.target) })),
        },
        selection: selection?.kind === 'node' && selection.id === action.id ? { kind: 'node', id: action.newId } : selection,
      }
    }
    case 'connect': {
      const known = (id: string) => doc.nodes.some((n) => n.id === id)
      const duplicate = doc.edges.some((e) => e.source === action.source && e.target === action.target && e.kind === action.kind)
      if (!known(action.source) || !known(action.target) || duplicate) {
        return null
      }
      const id = nextEdgeId(doc, action.source, action.target)
      return { doc: { ...doc, edges: [...doc.edges, { id, source: action.source, target: action.target, kind: action.kind }] } }
    }
    case 'update-edge': {
      if (!doc.edges.some((e) => e.id === action.id)) {
        return null
      }
      return {
        doc: {
          ...doc,
          edges: doc.edges.map((e) => {
            if (e.id !== action.id) {
              return e
            }
            const next = { ...e, kind: action.kind }
            delete next.maxIterations
            return action.kind === 'reject' && action.maxIterations !== undefined ? { ...next, maxIterations: action.maxIterations } : next
          }),
        },
        key: `edge:${action.id}`,
      }
    }
    case 'remove': {
      const { target } = action
      if (target.kind === 'node') {
        if (!doc.nodes.some((n) => n.id === target.id)) {
          return null
        }
        return {
          doc: { ...doc, nodes: doc.nodes.filter((n) => n.id !== target.id), edges: doc.edges.filter((e) => e.source !== target.id && e.target !== target.id) },
          selection: null,
        }
      }
      if (!doc.edges.some((e) => e.id === target.id)) {
        return null
      }
      return { doc: { ...doc, edges: doc.edges.filter((e) => e.id !== target.id) }, selection: null }
    }
    case 'layout': {
      const moved = doc.nodes.map((n) => {
        const p = action.positions.get(n.id)
        return p && (p.x !== n.position.x || p.y !== n.position.y) ? { ...n, position: p } : n
      })
      return moved.some((n, i) => n !== doc.nodes[i]) ? { doc: { ...doc, nodes: moved } } : null
    }
    default:
      return null
  }
}

export function editorReducer(state: EditorState, action: EditorAction): EditorState {
  switch (action.type) {
    case 'select':
      return { ...state, selection: stillThere(state.present, action.selection), lastKey: null }
    case 'undo': {
      const previous = state.past.at(-1)
      if (!previous) {
        return state
      }
      return { past: state.past.slice(0, -1), present: previous, future: [state.present, ...state.future], selection: stillThere(previous, state.selection), lastKey: null }
    }
    case 'redo': {
      const [next, ...rest] = state.future
      if (!next) {
        return state
      }
      return { past: [...state.past, state.present], present: next, future: rest, selection: stillThere(next, state.selection), lastKey: null }
    }
    default: {
      const result = edit(state.present, action, state.selection)
      if (!result) {
        return state
      }
      const key = result.key ?? null
      const coalesce = key !== null && key === state.lastKey
      const past = coalesce ? state.past : [...state.past, state.present].slice(-HISTORY_LIMIT)
      return { past, present: result.doc, future: [], selection: result.selection === undefined ? state.selection : result.selection, lastKey: key }
    }
  }
}
