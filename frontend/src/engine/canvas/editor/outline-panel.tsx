import { Button } from '../../../components/ui/button'
import { cn } from '../../../lib/utils'
import { diagnosticsFor, edgeText, nodeText, nodeTitle, problemCount, type CanvasDiagnostic, type CanvasDocument } from './canvas-document'
import type { EditorAction, Selection } from './canvas-history'

const rowButton =
  'flex-1 rounded-md border border-border px-3 py-1.5 text-left text-sm hover:bg-muted focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring'

/** The outline row button of a node, for moving focus to it (from a diagnostic, after adding a node). */
export const outlineNodeSelector = (id: string) => `[data-outline-node="${CSS.escape(id)}"]`

/**
 * FR-461, §8: the outline: every node and edge of the canvas as text, in document order, with its problems. It is the
 * screen-reader and keyboard path to the canvas: a row selects its node or edge (the inspector then edits it), and
 * Delete removes it.
 */
export function OutlinePanel({
  doc,
  selection,
  diagnostics,
  readOnly,
  dispatch,
}: {
  doc: CanvasDocument
  selection: Selection
  diagnostics: readonly CanvasDiagnostic[]
  readOnly: boolean
  dispatch: (action: EditorAction) => void
}) {
  const withProblems = (text: string, n: number) => (n > 0 ? `${text}, ${problemCount(n)}` : text)
  return (
    <section aria-labelledby="canvas-outline-title" className="flex flex-col gap-2">
      <h3 id="canvas-outline-title" className="label text-muted-foreground">
        Outline
      </h3>
      <h4 className="text-xs font-medium text-muted-foreground">Nodes</h4>
      {doc.nodes.length === 0 ? (
        <p className="text-sm text-muted-foreground">No nodes yet.</p>
      ) : (
        <ul aria-label="Nodes" className="flex flex-col gap-1">
          {doc.nodes.map((node) => {
            const selected = selection?.kind === 'node' && selection.id === node.id
            const text = withProblems(nodeText(node), diagnosticsFor(diagnostics, { nodeId: node.id }).length)
            return (
              <li key={node.id} className="flex items-center gap-1" data-node-id={node.id}>
                <button
                  type="button"
                  data-outline-node={node.id}
                  aria-pressed={selected}
                  className={cn(rowButton, selected && 'ring-2 ring-ring')}
                  onClick={() => {
                    dispatch({ type: 'select', selection: selected ? null : { kind: 'node', id: node.id } })
                  }}
                >
                  {text}
                </button>
                {!readOnly && (
                  <Button
                    variant="ghost"
                    className="min-h-8 px-2"
                    aria-label={`Delete ${nodeTitle(node)}`}
                    onClick={() => {
                      dispatch({ type: 'remove', target: { kind: 'node', id: node.id } })
                    }}
                  >
                    Delete
                  </Button>
                )}
              </li>
            )
          })}
        </ul>
      )}
      <h4 className="text-xs font-medium text-muted-foreground">Edges</h4>
      {doc.edges.length === 0 ? (
        <p className="text-sm text-muted-foreground">No edges yet.</p>
      ) : (
        <ul aria-label="Edges" className="flex flex-col gap-1">
          {doc.edges.map((edge) => {
            const selected = selection?.kind === 'edge' && selection.id === edge.id
            const text = edgeText(doc, edge)
            return (
              <li key={edge.id} className="flex items-center gap-1" data-edge-id={edge.id}>
                <button
                  type="button"
                  aria-pressed={selected}
                  className={cn(rowButton, selected && 'ring-2 ring-ring')}
                  onClick={() => {
                    dispatch({ type: 'select', selection: selected ? null : { kind: 'edge', id: edge.id } })
                  }}
                >
                  {withProblems(text, diagnosticsFor(diagnostics, { edgeId: edge.id }).length)}
                </button>
                {!readOnly && (
                  <Button
                    variant="ghost"
                    className="min-h-8 px-2"
                    aria-label={`Delete edge ${text}`}
                    onClick={() => {
                      dispatch({ type: 'remove', target: { kind: 'edge', id: edge.id } })
                    }}
                  >
                    Delete
                  </Button>
                )}
              </li>
            )
          })}
        </ul>
      )}
      {doc.kept && (
        <p className="text-sm text-muted-foreground">
          {`This pipeline also has ${String(doc.kept.nodes.length)} node(s) and ${String(doc.kept.edges.length)} edge(s) the canvas can't show. They are kept as they are.`}
        </p>
      )}
    </section>
  )
}

/**
 * FR-460, FR-461: the live diagnostics as a list. A diagnostic about a node or an edge is a button that selects it and
 * moves focus to its outline row.
 */
export function DiagnosticsList({
  diagnostics,
  state,
  onShow,
}: {
  diagnostics: readonly CanvasDiagnostic[]
  state: 'checking' | 'checked' | 'failed' | 'idle'
  onShow: (diagnostic: CanvasDiagnostic) => void
}) {
  let summary: string
  if (state === 'failed') {
    summary = "The pipeline couldn't be checked. Problems show again after the next change."
  } else if (state === 'checking' && diagnostics.length === 0) {
    summary = 'Checking the pipeline…'
  } else if (diagnostics.length === 0) {
    summary = state === 'idle' ? '' : 'No problems: the pipeline compiles.'
  } else {
    summary = `${problemCount(diagnostics.length)}: a run or a publish needs none.`
  }
  return (
    <section aria-labelledby="canvas-problems-title" className="flex flex-col gap-2">
      <h3 id="canvas-problems-title" className="label text-muted-foreground">
        Problems
      </h3>
      <p role="status" className="text-sm text-muted-foreground">
        {summary}
      </p>
      {diagnostics.length > 0 && (
        <ul aria-label="Problems" className="flex flex-col gap-1">
          {diagnostics.map((d, i) => {
            const target = d.nodeId ?? d.edgeId
            const body = (
              <>
                <code className="font-mono text-xs">{d.code}</code> {d.message}
              </>
            )
            return (
              <li key={`${d.code}-${d.path}-${String(i)}`} className="text-sm">
                {target ? (
                  <button
                    type="button"
                    className="w-full rounded-md border border-destructive/50 px-3 py-1.5 text-left hover:bg-muted focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
                    onClick={() => {
                      onShow(d)
                    }}
                  >
                    {body}
                  </button>
                ) : (
                  <p className="rounded-md border border-destructive/50 px-3 py-1.5">{body}</p>
                )}
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
