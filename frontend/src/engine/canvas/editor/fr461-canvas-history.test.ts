import { describe, expect, it } from 'vitest'

import { reviewCanvas } from '../../../mocks/handlers/user-pack-store'
import { edgeText, nodeText, readCanvasDocument, writeCanvasDocument, type CanvasDocument } from './canvas-document'
import { canRedo, canUndo, editorReducer, HISTORY_LIMIT, initialEditorState, type EditorAction, type EditorState } from './canvas-history'
import { autoLayout } from './canvas-layout'

const run = (state: EditorState, ...actions: EditorAction[]) => actions.reduce(editorReducer, state)
const empty = () => initialEditorState({ nodes: [], edges: [] })
const ids = (doc: CanvasDocument) => doc.nodes.map((n) => n.id)

describe('FR-461: the canvas history reducer', () => {
  it('FR461_history_add_connect_undo_redo: each edit is one undo step; redo replays it', () => {
    let s = run(empty(), { type: 'add-node', nodeType: 'agent' }, { type: 'add-node', nodeType: 'gate' })
    expect(ids(s.present)).toEqual(['agent_1', 'gate_1'])
    expect(s.selection).toEqual({ kind: 'node', id: 'gate_1' })
    s = editorReducer(s, { type: 'connect', source: 'agent_1', target: 'gate_1', kind: 'success' })
    expect(s.present.edges.map((e) => edgeText(s.present, e))).toEqual(['Agent 1 to Gate 1, success'])
    s = editorReducer(s, { type: 'undo' })
    expect(s.present.edges).toEqual([])
    expect(ids(s.present)).toEqual(['agent_1', 'gate_1'])
    expect(canRedo(s)).toBe(true)
    s = editorReducer(s, { type: 'redo' })
    expect(s.present.edges).toHaveLength(1)
    s = run(s, { type: 'undo' }, { type: 'undo' }, { type: 'undo' })
    expect(s.present.nodes).toEqual([])
    expect(canUndo(s)).toBe(false)
    expect(s.selection).toBeNull()
  })

  it('FR461_history_new_edit_clears_redo: an edit after undo drops the redo stack', () => {
    const s = run(empty(), { type: 'add-node', nodeType: 'agent' }, { type: 'undo' }, { type: 'add-node', nodeType: 'end' })
    expect(canRedo(s)).toBe(false)
    expect(ids(s.present)).toEqual(['done'])
  })

  it('FR461_history_coalesce: typing in one field is one step; nudges of one node are one step', () => {
    let s = run(empty(), { type: 'add-node', nodeType: 'agent' })
    for (const title of ['D', 'Dr', 'Dra', 'Draft']) {
      s = editorReducer(s, { type: 'update-node', id: 'agent_1', field: 'title', data: { ...s.present.nodes[0]?.data, title } })
    }
    expect(s.past).toHaveLength(2)
    s = run(s, { type: 'nudge', id: 'agent_1', dx: 20, dy: 0 }, { type: 'nudge', id: 'agent_1', dx: 20, dy: 0 })
    expect(s.present.nodes[0]?.position).toEqual({ x: 40, y: 0 })
    expect(s.past).toHaveLength(3)
    s = editorReducer(s, { type: 'undo' })
    expect(s.present.nodes[0]?.position).toEqual({ x: 0, y: 0 })
    expect(s.present.nodes[0]?.data.title).toBe('Draft')
  })

  it('FR461_history_remove_and_rename: deleting a node drops its edges; renaming follows them', () => {
    const start = initialEditorState(readCanvasDocument(reviewCanvas()))
    let s = editorReducer(start, { type: 'rename-node', id: 'review', newId: 'approve' })
    expect(s.present.edges.map((e) => `${e.source}>${e.target}`)).toEqual(['draft>approve', 'approve>done', 'approve>draft'])
    expect(editorReducer(s, { type: 'rename-node', id: 'approve', newId: 'draft' })).toBe(s)
    s = editorReducer(s, { type: 'remove', target: { kind: 'node', id: 'approve' } })
    expect(ids(s.present)).toEqual(['draft', 'done'])
    expect(s.present.edges).toEqual([])
    expect(editorReducer(s, { type: 'undo' }).present.edges).toHaveLength(3)
  })

  it('FR461_history_no_op: an edit that changes nothing adds no step; a duplicate edge is refused', () => {
    const s = run(empty(), { type: 'add-node', nodeType: 'agent' }, { type: 'add-node', nodeType: 'gate' }, { type: 'connect', source: 'agent_1', target: 'gate_1', kind: 'success' })
    expect(editorReducer(s, { type: 'connect', source: 'agent_1', target: 'gate_1', kind: 'success' })).toBe(s)
    expect(editorReducer(s, { type: 'move-node', id: 'agent_1', position: s.present.nodes[0]?.position ?? { x: 0, y: 0 } })).toBe(s)
    expect(editorReducer(s, { type: 'remove', target: { kind: 'edge', id: 'nope' } })).toBe(s)
  })

  it('FR461_history_limit: at most HISTORY_LIMIT undo steps are kept', () => {
    let s = empty()
    for (let i = 0; i < HISTORY_LIMIT + 10; i += 1) {
      s = editorReducer(s, { type: 'add-node', nodeType: 'agent' })
    }
    expect(s.past).toHaveLength(HISTORY_LIMIT)
  })
})

describe('FR-461: the document and auto-layout', () => {
  it('FR461_document_round_trip: reads §4.106 and writes plain whole-number positions, without empty strings', () => {
    const doc = readCanvasDocument(reviewCanvas())
    expect(doc.nodes.map(nodeText)).toEqual(['Draft, Agent node, agent writer', 'Review, Gate node, approves post_draft', 'Done, End node, run completes'])
    const odd: CanvasDocument = {
      nodes: [{ id: 'draft', type: 'gate', position: { x: -0.2, y: 1e21 }, data: { agent: 'writer', gateType: 'x', description: '' } }],
      edges: [],
    }
    const written = writeCanvasDocument(odd).nodes[0] as { position: unknown; data: unknown }
    expect(JSON.stringify(written.position)).toBe('{"x":0,"y":1000000}')
    expect(written.data).toEqual({ agent: 'writer', gateType: 'x' })
    expect(readCanvasDocument('nonsense')).toEqual({ nodes: [], edges: [] })
  })

  it('FR461_document_keeps_unknown: unreadable nodes and edges and unknown keys are saved back unchanged', () => {
    const raw = {
      nodes: [
        { id: 'draft', type: 'agent', position: { x: 0, y: 0 }, data: { agent: 'writer', note: 'mine', modes: ['strict', 'odd'] }, width: 200 },
        { id: 'later', type: 'router', position: { x: 1, y: 1 }, data: {} },
      ],
      edges: [
        { id: 'e1', source: 'draft', target: 'later', kind: 'route' },
        { id: 'e2', source: 'draft', target: 'later', label: 'keep' },
      ],
    }
    const doc = readCanvasDocument(raw)
    expect(doc.nodes.map((n) => n.id)).toEqual(['draft'])
    const moved = editorReducer(initialEditorState(doc), { type: 'nudge', id: 'draft', dx: 20, dy: 0 })
    const back = editorReducer(moved, { type: 'update-edge', id: 'e2', kind: 'reject', maxIterations: 2 }).present
    expect(writeCanvasDocument(back)).toEqual({
      nodes: [
        { width: 200, id: 'draft', type: 'agent', position: { x: 20, y: 0 }, data: { note: 'mine', modes: ['strict', 'odd'], agent: 'writer' } },
        raw.nodes[1],
      ],
      edges: [{ label: 'keep', id: 'e2', source: 'draft', target: 'later', kind: 'reject', maxIterations: 2 }, raw.edges[0]],
    })
  })

  it('FR461_auto_layout: places nodes left to right along success edges, deterministically', () => {
    const doc = readCanvasDocument(reviewCanvas())
    const scrambled: CanvasDocument = { ...doc, nodes: doc.nodes.map((n, i) => ({ ...n, position: { x: 900 - i * 300, y: i * 77 } })) }
    const positions = autoLayout(scrambled)
    const x = (id: string) => positions.get(id)?.x ?? NaN
    expect(x('draft')).toBeLessThan(x('review'))
    expect(x('review')).toBeLessThan(x('done'))
    expect(autoLayout(scrambled)).toEqual(positions)
    const s = editorReducer(initialEditorState(scrambled), { type: 'layout', positions })
    expect(s.present.nodes.find((n) => n.id === 'done')?.position).toEqual(positions.get('done'))
  })
})
