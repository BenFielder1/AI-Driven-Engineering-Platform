import '@xyflow/react/dist/style.css'

import {
  Background,
  Controls,
  Handle,
  MarkerType,
  MiniMap,
  Position,
  ReactFlow,
  ReactFlowProvider,
  useReactFlow,
  type Connection,
  type Edge,
  type Node,
  type NodeChangeset,
  type NodeProps,
  type NodeTypes,
} from '@xyflow/react'
import { useMemo, useState, type CSSProperties, type DragEvent } from 'react'

import { Badge } from '../../../components/ui/badge'
import { useResolvedTheme } from '../../../lib/theme'
import { cn } from '../../../lib/utils'
import { edgeColours, edgeStyle } from '../node-state'
import {
  diagnosticsFor,
  edgeText,
  nodeDetail,
  nodeCheckRules,
  nodeTitle,
  nodeTypeLabels,
  problemCount,
  type CanvasDiagnostic,
  type CanvasDocument,
  PALETTE_MIME,
  type CanvasNode,
  type PalettePayload,
} from './canvas-document'
import type { EditorAction, Selection } from './canvas-history'
import { nodeSize } from './canvas-layout'

export interface EditorFlowProps {
  doc: CanvasDocument
  selection: Selection
  diagnostics: readonly CanvasDiagnostic[]
  readOnly: boolean
  dispatch: (action: EditorAction) => void
}

interface EditorNodeData extends Record<string, unknown> {
  node: CanvasNode
  problems: number
  readOnly: boolean
}
type EditorNode = Node<EditorNodeData, 'canvas'>

const handleClass = '!h-3 !w-3 !border-2 !border-background !bg-muted-foreground'

function CanvasNodeView({ data, selected }: NodeProps<EditorNode>) {
  const { node, problems, readOnly } = data
  const end = node.type === 'end'
  // FR-513: the check rules the node names (a Compute or Data source node's own rule is in its detail line).
  const named = nodeCheckRules(node)
  const rules = [...new Set([...named.requires, ...named.validators, ...named.veto])]
  return (
    <>
      <Handle type="target" position={Position.Left} isConnectable={!readOnly} className={handleClass} />
      <div
        data-testid={`canvas-node-${node.id}`}
        className={cn(
          'flex h-full w-full flex-col justify-center gap-0.5 border-2 bg-card px-3 py-2 text-card-foreground',
          end ? 'items-center rounded-full text-center' : 'rounded-md',
          problems > 0 ? 'border-destructive' : end ? (node.data.status === 'failed' ? 'border-destructive/60' : 'border-success/70') : 'border-border',
          selected && 'ring-2 ring-ring ring-offset-1 ring-offset-background',
        )}
      >
        <span className="truncate text-sm font-medium">{nodeTitle(node)}</span>
        <span className="truncate text-xs text-muted-foreground">
          {nodeTypeLabels[node.type]}
          {end ? '' : ` · ${nodeDetail(node) ?? ''}`}
        </span>
        {(problems > 0 || rules.length > 0) && (
          <span className="flex min-w-0 items-center gap-1">
            {problems > 0 && <Badge tone="danger">{problemCount(problems)}</Badge>}
            {rules.length > 0 && (
              <span className="truncate text-xs text-muted-foreground" data-testid={`canvas-node-rules-${node.id}`}>
                {`Rules: ${rules.join(', ')}`}
              </span>
            )}
          </span>
        )}
      </div>
      {!end && <Handle type="source" position={Position.Right} isConnectable={!readOnly} className={handleClass} />}
    </>
  )
}

const flowNodeTypes: NodeTypes = { canvas: CanvasNodeView }

const themeVariables = {
  '--xy-background-color': 'var(--color-background)',
  '--xy-background-pattern-color': 'var(--color-border)',
  '--xy-edge-label-background-color': 'var(--color-card)',
  '--xy-edge-label-color': 'var(--color-foreground)',
  '--xy-controls-button-background-color': 'var(--color-card)',
  '--xy-controls-button-background-color-hover': 'var(--color-muted)',
  '--xy-controls-button-color': 'var(--color-foreground)',
  '--xy-controls-button-color-hover': 'var(--color-foreground)',
  '--xy-controls-button-border-color': 'var(--color-border)',
  '--xy-minimap-background-color': 'var(--color-card)',
  '--xy-attribution-background-color': 'transparent',
} as CSSProperties

function Flow({ doc, selection, diagnostics, readOnly, dispatch }: EditorFlowProps) {
  const theme = useResolvedTheme()
  const flow = useReactFlow()
  // A node being dragged follows the pointer here; the document changes once, when the drag ends (one undo step).
  const [dragging, setDragging] = useState<ReadonlyMap<string, { x: number; y: number }>>(new Map())

  const nodes = useMemo<EditorNode[]>(
    () =>
      doc.nodes.map((node) => ({
        id: node.id,
        type: 'canvas',
        position: dragging.get(node.id) ?? node.position,
        ...nodeSize(node),
        data: { node, problems: diagnosticsFor(diagnostics, { nodeId: node.id }).length, readOnly },
        selected: selection?.kind === 'node' && selection.id === node.id,
        draggable: !readOnly,
        connectable: !readOnly,
        selectable: true,
        focusable: false,
        deletable: false,
      })),
    [doc.nodes, dragging, diagnostics, readOnly, selection],
  )

  const edges = useMemo<Edge[]>(
    () =>
      doc.edges.map((edge) => {
        const problems = diagnosticsFor(diagnostics, { edgeId: edge.id }).length
        const selected = selection?.kind === 'edge' && selection.id === edge.id
        const style = edgeStyle(edge.kind)
        const colour = problems > 0 ? 'var(--color-destructive)' : edgeColours[edge.kind]
        const caption = [edge.kind === 'success' ? null : edge.kind, problems > 0 ? problemCount(problems) : null].filter(Boolean).join(' · ')
        return {
          id: edge.id,
          source: edge.source,
          target: edge.target,
          type: 'smoothstep',
          label: caption || undefined,
          ariaLabel: problems > 0 ? `${edgeText(doc, edge)}, ${problemCount(problems)}` : edgeText(doc, edge),
          style: { ...style, stroke: colour, strokeWidth: selected ? 3 : problems > 0 ? 2.5 : 1.5 },
          markerEnd: { type: MarkerType.ArrowClosed, color: colour },
          labelStyle: { fill: 'var(--color-foreground)', fontSize: 11 },
          labelBgStyle: { fill: 'var(--color-card)' },
          selected,
          focusable: false,
          deletable: false,
          className: `edge-${edge.kind}`,
        }
      }),
    [doc, diagnostics, selection],
  )

  const onNodesChange = (changes: NodeChangeset<EditorNode>) => {
    const moving = changes.getByType('position').filter((c) => c.dragging && c.position)
    if (moving.length > 0) {
      setDragging((current) => {
        const next = new Map(current)
        for (const c of moving) {
          if (c.position) {
            next.set(c.id, c.position)
          }
        }
        return next
      })
    }
  }

  const onDrop = (event: DragEvent) => {
    event.preventDefault()
    const raw = event.dataTransfer.getData(PALETTE_MIME)
    if (readOnly || !raw) {
      return
    }
    const payload = JSON.parse(raw) as PalettePayload
    const position = flow.screenToFlowPosition({ x: event.clientX, y: event.clientY })
    dispatch({ type: 'add-node', nodeType: payload.nodeType, ...(payload.preset ? { preset: payload.preset } : {}), position: { x: Math.round(position.x), y: Math.round(position.y) } })
  }

  return (
    <div className="h-full w-full" style={themeVariables} onDragOver={(e) => { e.preventDefault() }} onDrop={onDrop}>
      <ReactFlow
        nodes={nodes}
        edges={edges}
        nodeTypes={flowNodeTypes}
        forceColorMode={theme}
        fitView
        fitViewOptions={{ padding: 0.2 }}
        minZoom={0.2}
        maxZoom={2}
        nodesDraggable={!readOnly}
        nodesConnectable={!readOnly}
        nodesFocusable={false}
        edgesFocusable={false}
        elementsSelectable
        deleteKeyCode={null}
        selectionKeyCode={null}
        multiSelectionKeyCode={null}
        disableKeyboardA11y
        attributionPosition="top-right"
        preventScrolling={false}
        onNodesChange={onNodesChange}
        onNodeDragStop={(_, node) => {
          setDragging(new Map())
          dispatch({ type: 'move-node', id: node.id, position: { x: Math.round(node.position.x), y: Math.round(node.position.y) } })
        }}
        onNodeClick={(_, node) => {
          dispatch({ type: 'select', selection: { kind: 'node', id: node.id } })
        }}
        onEdgeClick={(_, edge) => {
          dispatch({ type: 'select', selection: { kind: 'edge', id: edge.id } })
        }}
        onPaneClick={() => {
          dispatch({ type: 'select', selection: null })
        }}
        onConnect={(c: Connection) => {
          dispatch({ type: 'connect', source: c.source, target: c.target, kind: 'success' })
        }}
      >
        <Background gap={20} />
        <MiniMap pannable zoomable ariaLabel="Minimap" nodeColor="var(--color-muted)" nodeStrokeColor="var(--color-border)" maskColor="color-mix(in oklab, var(--color-background) 60%, transparent)" />
        <Controls showInteractive={false} position="bottom-left" />
      </ReactFlow>
    </div>
  )
}

/** FR-461: the editable `@xyflow/react` canvas (loaded on demand): drag, connect, select, zoom, minimap. */
export default function EditorFlow(props: EditorFlowProps) {
  return (
    <ReactFlowProvider>
      <Flow {...props} />
    </ReactFlowProvider>
  )
}
