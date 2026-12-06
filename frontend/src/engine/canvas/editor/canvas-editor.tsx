import { lazy, Suspense, useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'

import { Button } from '../../../components/ui/button'
import { LoadingState } from '../../../components/ui/states'
import { edgeText, nodeText, type CanvasDiagnostic, type CanvasDocument } from './canvas-document'
import { canRedo, canUndo, editorReducer, initialEditorState, NUDGE, NUDGE_LARGE, type EditorAction, type EditorState } from './canvas-history'
import { autoLayout } from './canvas-layout'
import { Inspector } from './inspector'
import { DiagnosticsList, OutlinePanel, outlineNodeSelector } from './outline-panel'
import { Palette, type CanvasCatalog } from './palette'

// Loaded on demand: only the canvas editor loads @xyflow/react (SPEC §7, the first-load budget).
const EditorFlow = lazy(() => import('./editor-flow'))

export type DiagnosticsState = 'idle' | 'checking' | 'checked' | 'failed'

export interface CanvasEditorProps {
  /** The document to start from (the editor keeps its own state and history from then on). */
  initial: CanvasDocument
  catalog: CanvasCatalog
  /** A Viewer: no palette, no edits; the canvas, inspector and outline still show everything. */
  readOnly: boolean
  diagnostics: readonly CanvasDiagnostic[]
  diagnosticsState: DiagnosticsState
  /** Each new document after an edit, undo or redo (the host saves and validates it). */
  onChange: (doc: CanvasDocument) => void
  /** The pipeline's title, naming the canvas. */
  title: string
  /** The host's save state, shown in the toolbar. */
  status?: ReactNode
}

const typing = (target: EventTarget) =>
  target instanceof HTMLElement && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))

const arrows: Record<string, [number, number]> = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }

/** What an edit did, for the live region (so a keyboard or screen-reader user hears the result). */
function announce(before: EditorState, after: EditorState, action: EditorAction): string | null {
  if (before === after) {
    return null
  }
  const doc = after.present
  switch (action.type) {
    case 'add-node': {
      const node = after.selection?.kind === 'node' ? doc.nodes.find((n) => n.id === after.selection?.id) : undefined
      return node ? `Added ${nodeText(node)}.` : null
    }
    case 'connect': {
      const edge = doc.edges.at(-1)
      return edge ? `Connected ${edgeText(doc, edge)}.` : null
    }
    case 'remove':
      return action.target.kind === 'node' ? 'Node deleted.' : 'Edge deleted.'
    case 'undo':
      return 'Undone.'
    case 'redo':
      return 'Redone.'
    case 'layout':
      return 'Nodes laid out left to right.'
    default:
      return null
  }
}

/**
 * FR-461: the canvas editor. A palette (Agent, Gate, Flow, End and the host's components), the `@xyflow/react` canvas
 * (drag, connect, zoom, minimap), an inspector for the selected node or edge, undo/redo, auto-layout, and the live
 * diagnostics on nodes, edges and in a list. Everything the mouse does has a keyboard path: palette items add with
 * Enter, the inspector connects ("Connect to…"), the outline selects and deletes, and the shortcuts below. Pack-agnostic:
 * the host passes the catalog and saves what `onChange` reports.
 */
export function CanvasEditor({ initial, catalog, readOnly, diagnostics, diagnosticsState, onChange, title, status }: CanvasEditorProps) {
  const [state, setState] = useState<EditorState>(() => initialEditorState(initial))
  const [message, setMessage] = useState('')
  const root = useRef<HTMLDivElement>(null)
  const hintId = useId()
  const reported = useRef(state.present)

  const dispatch = (action: EditorAction) => {
    if (readOnly && action.type !== 'select') {
      return
    }
    setState((before) => {
      const after = editorReducer(before, action)
      const said = announce(before, after, action)
      if (said) {
        setMessage(said)
      }
      return after
    })
    if (action.type === 'remove') {
      keepFocus(action.target)
    }
  }

  /**
   * §8: after a delete, focus that was on a removed control (an outline row, the inspector's Delete) goes to the row
   * that took its place in the outline, else the one before, else the canvas.
   */
  const keepFocus = (target: Exclude<EditorState['selection'], null>) => {
    const list = target.kind === 'node' ? state.present.nodes : state.present.edges
    const index = Math.max(0, list.findIndex((item) => item.id === target.id))
    requestAnimationFrame(() => {
      const active = document.activeElement
      if (active && active !== document.body && active.isConnected) {
        return
      }
      const rows = root.current?.querySelectorAll<HTMLElement>(target.kind === 'node' ? '[data-outline-node]' : '[data-edge-id] > button:first-child') ?? []
      const next = rows[Math.min(index, rows.length - 1)] ?? root.current?.querySelector<HTMLElement>('[data-testid="pipeline-canvas"]')
      next?.focus()
    })
  }

  useEffect(() => {
    if (reported.current !== state.present) {
      reported.current = state.present
      onChange(state.present)
    }
  }, [state.present, onChange])

  const nudge = (event: KeyboardEvent, always: boolean) => {
    const delta = arrows[event.key]
    if (!delta || !(always || event.altKey) || readOnly || state.selection?.kind !== 'node') {
      return false
    }
    const step = event.shiftKey ? NUDGE_LARGE : NUDGE
    dispatch({ type: 'nudge', id: state.selection.id, dx: delta[0] * step, dy: delta[1] * step })
    event.preventDefault()
    return true
  }

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (typing(event.target)) {
      return
    }
    const mod = event.ctrlKey || event.metaKey
    const key = event.key.toLowerCase()
    if (mod && key === 'z') {
      dispatch({ type: event.shiftKey ? 'redo' : 'undo' })
      event.preventDefault()
    } else if (mod && key === 'y') {
      dispatch({ type: 'redo' })
      event.preventDefault()
    } else if ((event.key === 'Delete' || event.key === 'Backspace') && state.selection && !readOnly) {
      dispatch({ type: 'remove', target: state.selection })
      event.preventDefault()
    } else if (event.key === 'Escape' && state.selection) {
      dispatch({ type: 'select', selection: null })
    } else {
      nudge(event, false)
    }
  }

  const showDiagnostic = (d: CanvasDiagnostic) => {
    const selection = d.nodeId ? { kind: 'node' as const, id: d.nodeId } : d.edgeId ? { kind: 'edge' as const, id: d.edgeId } : null
    dispatch({ type: 'select', selection })
    requestAnimationFrame(() => {
      const target = d.nodeId
        ? root.current?.querySelector<HTMLElement>(outlineNodeSelector(d.nodeId))
        : root.current?.querySelector<HTMLElement>(`[data-edge-id="${CSS.escape(d.edgeId ?? '')}"] button`)
      target?.focus()
    })
  }

  return (
    <div ref={root} role="group" aria-label={`${title} canvas editor`} onKeyDown={onKeyDown} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-2">
        {!readOnly && (
          <>
            <Button variant="secondary" disabled={!canUndo(state)} onClick={() => { dispatch({ type: 'undo' }) }} aria-keyshortcuts="Control+Z">
              Undo
            </Button>
            <Button variant="secondary" disabled={!canRedo(state)} onClick={() => { dispatch({ type: 'redo' }) }} aria-keyshortcuts="Control+Shift+Z">
              Redo
            </Button>
            <Button variant="secondary" disabled={state.present.nodes.length === 0} onClick={() => { dispatch({ type: 'layout', positions: autoLayout(state.present) }) }}>
              Auto-layout
            </Button>
          </>
        )}
        <div className="ml-auto">{status}</div>
      </div>
      <p className="sr-only" role="status" aria-live="polite">
        {message}
      </p>
      <div className={readOnly ? 'grid gap-4 lg:grid-cols-[minmax(0,1fr)_18rem]' : 'grid gap-4 lg:grid-cols-[11rem_minmax(0,1fr)_18rem]'}>
        {!readOnly && <Palette catalog={catalog} dispatch={dispatch} />}
        <div className="flex min-w-0 flex-col gap-2">
          <p id={hintId} className="text-xs text-muted-foreground">
            {readOnly
              ? 'Select a node or an edge to see its settings. The outline below lists the same nodes and edges as text.'
              : 'Drag from the palette, connect handles, or use the keyboard: arrow keys move the selected node (Shift: further). The outline lists the same nodes and edges as text.'}
          </p>
          <div
            tabIndex={0}
            role="group"
            aria-label={`${title} canvas`}
            aria-describedby={hintId}
            data-testid="pipeline-canvas"
            className="h-[30rem] w-full overflow-hidden rounded-md border border-border bg-background focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            onKeyDown={(e) => {
              if (e.target === e.currentTarget && nudge(e, true)) {
                e.stopPropagation()
              }
            }}
          >
            <Suspense fallback={<LoadingState label="Loading the canvas…" />}>
              <EditorFlow doc={state.present} selection={state.selection} diagnostics={diagnostics} readOnly={readOnly} dispatch={dispatch} />
            </Suspense>
          </div>
          <details className="text-xs text-muted-foreground">
            <summary className="cursor-pointer">Keyboard</summary>
            <ul className="mt-1 list-disc pl-5">
              <li>Palette items: Enter adds the node next to the selected one.</li>
              <li>Outline: Enter selects a node or edge; the inspector then edits it and “Connect to…” adds an edge.</li>
              <li>Arrow keys on the canvas, or Alt + arrow keys anywhere in the editor, move the selected node.</li>
              <li>Delete removes the selection; Escape clears it; Ctrl+Z undoes, Ctrl+Shift+Z or Ctrl+Y redoes.</li>
            </ul>
          </details>
        </div>
        <Inspector doc={state.present} selection={state.selection} catalog={catalog} diagnostics={diagnostics} readOnly={readOnly} dispatch={dispatch} />
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <OutlinePanel doc={state.present} selection={state.selection} diagnostics={diagnostics} readOnly={readOnly} dispatch={dispatch} />
        <DiagnosticsList diagnostics={diagnostics} state={diagnosticsState} onShow={showDiagnostic} />
      </div>
    </div>
  )
}

