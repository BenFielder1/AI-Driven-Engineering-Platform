import '@xyflow/react/dist/style.css'

import {
  BaseEdge,
  Controls,
  getSmoothStepPath,
  Handle,
  MarkerType,
  Position,
  ReactFlow,
  type Edge,
  type EdgeProps,
  type EdgeTypes,
  type Node,
  type NodeProps,
  type NodeTypes,
} from '@xyflow/react'
import { useMemo, type CSSProperties, type ReactNode } from 'react'

import { useResolvedTheme } from '../../lib/theme'
import { cn } from '../../lib/utils'
import type { StatusStyle } from '../../lib/status'
import type { GraphEdge, GraphNode } from '../api/types'
import { LANE_LABEL, type GraphLayout, type LaidOutNode } from './graph-layout'
import { useGraphBuiltIns } from './built-in-names'
import { NodeContent, nodeLabel } from './node-content'
import { edgeCaption, edgeColours, edgeGate, edgeStyle, type NodeRunData } from './node-state'

/**
 * FR-450: the read-only `@xyflow/react` drawing of a laid-out graph (loaded on demand, so only pages that draw a graph
 * load the library). Positions come from `layoutGraph`; nothing is dragged, connected or selected by the library. Each
 * stage is a real button (one tab stop, named by its title, state, entries and gate) that picks the stage. Colours are
 * the design tokens, so the graph follows the light and dark themes; nothing animates. FR-556: an edge into a gated
 * stage is drawn with the gate's gap and state (`GatedEdgeView`).
 */
export interface FlowCanvasProps {
  layout: GraphLayout
  runData: ReadonlyMap<string, NodeRunData> | null
  pickedStageId: string | null
  onPick: ((stageId: string) => void) | null
  label: string
  describedBy: string
}

interface CanvasNodeData extends Record<string, unknown> {
  laid: LaidOutNode
  run: NodeRunData | null
  picked: boolean
  onPick: ((stageId: string) => void) | null
}
type CanvasNode = Node<CanvasNodeData, 'stage' | 'stageGroup' | 'end'>

const hidden = '!pointer-events-none !min-h-0 !min-w-0 !border-0 !bg-transparent !opacity-0'

function Ports() {
  return (
    <>
      <Handle type="target" position={Position.Left} isConnectable={false} className={hidden} />
      <Handle type="source" position={Position.Right} isConnectable={false} className={hidden} />
    </>
  )
}

const stateRing: Partial<Record<NodeRunData['state'], string>> = {
  active: 'border-primary',
  failed: 'border-destructive',
  vetoed: 'border-destructive',
  completed: 'border-success/60',
}

function Pick({ data, className, children }: { data: CanvasNodeData; className: string; children: ReactNode }) {
  const { laid, run, picked, onPick } = data
  const builtIns = useGraphBuiltIns()
  const stageId = laid.node.stageId
  const classes = cn(
    'nopan pointer-events-auto rounded-md border bg-card p-2 text-card-foreground',
    run ? (stateRing[run.state] ?? 'border-border') : 'border-border',
    picked && 'ring-2 ring-ring ring-offset-1 ring-offset-background',
    className,
  )
  if (onPick && stageId) {
    return (
      <button
        type="button"
        aria-label={nodeLabel(laid.node, run, builtIns)}
        aria-pressed={picked}
        onClick={() => {
          onPick(stageId)
        }}
        className={cn(classes, 'cursor-pointer hover:bg-muted focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring')}
      >
        {children}
      </button>
    )
  }
  return <div className={classes}>{children}</div>
}

function StageNode({ data }: NodeProps<CanvasNode>) {
  return (
    <>
      <Ports />
      <Pick data={data} className="flex h-full w-full items-start">
        <NodeContent node={data.laid.node} data={data.run} compact />
      </Pick>
    </>
  )
}

function EndNode({ data }: NodeProps<CanvasNode>) {
  const { laid, run } = data
  const builtIns = useGraphBuiltIns()
  const reached = run?.state === 'completed' || run?.state === 'failed'
  return (
    <>
      <Ports />
      <div
        aria-label={nodeLabel(laid.node, run, builtIns)}
        role="img"
        className={cn(
          'flex h-full w-full items-center justify-center rounded-full border-2 bg-card px-3 text-center text-sm font-medium',
          laid.node.endStatus === 'failed' ? 'border-destructive/70' : 'border-success/70',
          reached && 'bg-muted',
        )}
      >
        {laid.node.title}
      </div>
    </>
  )
}

function GroupNode({ data }: NodeProps<CanvasNode>) {
  const { laid } = data
  return (
    <>
      <Ports />
      <div className="relative h-full w-full rounded-lg border border-dashed border-border bg-muted/30">
        <div className="absolute inset-x-3 top-3">
          <Pick data={data} className="flex w-full items-start">
            <NodeContent node={laid.node} data={data.run} compact />
          </Pick>
        </div>
        {laid.lanes.map((lane) => (
          <div
            key={lane.id}
            className="absolute rounded-md border border-border/60 bg-background/60"
            style={{ left: lane.x, top: lane.y, width: lane.width, height: lane.height }}
          >
            <span className="block truncate px-2 text-xs text-muted-foreground" style={{ lineHeight: `${String(LANE_LABEL)}px` }}>
              {lane.label}
            </span>
          </div>
        ))}
      </div>
    </>
  )
}

const nodeTypes: NodeTypes = { stage: StageNode, stageGroup: GroupNode, end: EndNode }

/** FR-556: the gate's state colour on its gap (the design tokens; the word is on the node and in the edge's name). */
const gapColours: Record<StatusStyle, string> = {
  filled: 'var(--color-primary)',
  info: 'var(--color-primary)',
  success: 'var(--color-success)',
  warning: 'var(--color-warning)',
  destructive: 'var(--color-destructive)',
  neutral: 'var(--color-muted-foreground)',
}

interface GatedEdgeData extends Record<string, unknown> {
  kind: GraphEdge['kind']
  /** The gate's §4.127 style in this run; null on a definition graph (no run). */
  gateStyle: StatusStyle | null
}
type GatedEdge = Edge<GatedEdgeData, 'gated'>

/** The gap's size and how far before the target it sits (on the edge's last, horizontal segment). */
const GAP = 12
const GAP_OFFSET = 14

/**
 * FR-556, the gate motif: a forward edge into a gated stage is drawn with a visible gap just before the stage, two posts
 * either side of it in the gate's state colour, and (for "Waiting for you", the filled style) a filled signal dot in
 * the gap. Static: nothing animates, so reduced motion needs no fallback. The edge's accessible name says the gate's state.
 */
function GatedEdgeView({ id, sourceX, sourceY, targetX, targetY, sourcePosition, targetPosition, style, markerEnd, data }: EdgeProps<GatedEdge>) {
  const [path] = getSmoothStepPath({ sourceX, sourceY, sourcePosition, targetX, targetY, targetPosition })
  const colour = data?.gateStyle ? gapColours[data.gateStyle] : 'var(--color-muted-foreground)'
  const right = targetX - GAP_OFFSET
  const left = right - GAP
  return (
    <>
      <BaseEdge id={id} path={path} style={style} markerEnd={markerEnd} />
      <g aria-hidden data-testid="gate-gap" data-gate-style={data?.gateStyle ?? 'none'}>
        <rect x={left} y={targetY - 6} width={GAP} height={12} fill="var(--color-background)" />
        <line x1={left} x2={left} y1={targetY - 7} y2={targetY + 7} stroke={colour} strokeWidth={2} strokeLinecap="round" />
        <line x1={right} x2={right} y1={targetY - 7} y2={targetY + 7} stroke={colour} strokeWidth={2} strokeLinecap="round" />
        {data?.gateStyle === 'filled' && <circle cx={left + GAP / 2} cy={targetY} r={2.5} fill={colour} />}
      </g>
    </>
  )
}

const edgeTypes: EdgeTypes = { gated: GatedEdgeView }

/** The library's theme variables, set to the design tokens (so light and dark follow the app's theme). */
const themeVariables = {
  '--xy-background-color': 'var(--color-background)',
  '--xy-edge-label-background-color': 'var(--color-card)',
  '--xy-edge-label-color': 'var(--color-foreground)',
  '--xy-controls-button-background-color': 'var(--color-card)',
  '--xy-controls-button-background-color-hover': 'var(--color-muted)',
  '--xy-controls-button-color': 'var(--color-foreground)',
  '--xy-controls-button-color-hover': 'var(--color-foreground)',
  '--xy-controls-button-border-color': 'var(--color-border)',
  '--xy-attribution-background-color': 'transparent',
} as CSSProperties

export default function FlowCanvas({ layout, runData, pickedStageId, onPick, label, describedBy }: FlowCanvasProps) {
  const theme = useResolvedTheme()
  const nodes = useMemo<CanvasNode[]>(
    () =>
      layout.nodes.map((laid) => ({
        id: laid.id,
        type: laid.node.kind === 'end' ? 'end' : laid.lanes.length > 0 ? 'stageGroup' : 'stage',
        position: { x: laid.x, y: laid.y },
        width: laid.width,
        height: laid.height,
        ...(laid.parentId ? { parentId: laid.parentId, extent: 'parent' as const } : {}),
        data: {
          laid,
          run: runData?.get(laid.id) ?? null,
          picked: pickedStageId !== null && laid.node.stageId === pickedStageId && laid.node.groupId !== laid.node.stageId,
          onPick,
        },
        draggable: false,
        selectable: false,
        connectable: false,
        focusable: false,
        deletable: false,
      })),
    [layout, runData, pickedStageId, onPick],
  )
  const edges = useMemo<Edge[]>(() => {
    const titles = new Map(layout.nodes.map((n) => [n.id, n.node.title]))
    const graphNodes = new Map<string, GraphNode>(layout.nodes.map((n) => [n.id, n.node]))
    // Every edge is named (React Flow draws it as role=img): "Check to Draft, Route · Loop to draft · …"; FR-556: an
    // edge into a gated stage adds its gate and state ("…, through the gate Review: Waiting for approval").
    const edgeName = (edge: GraphEdge) => {
      const name = `${titles.get(edge.source) ?? edge.source} to ${titles.get(edge.target) ?? edge.target}`
      const caption = edgeCaption(edge)
      const gate = edgeGate(edge, graphNodes, runData)
      const through = gate ? `through the gate ${gate.name}${gate.status ? `: ${gate.status.word}` : ''}` : null
      return [name, caption, through].filter(Boolean).join(', ')
    }
    return layout.edges.map((e) => {
      const gate = edgeGate(e.edge, graphNodes, runData)
      return {
        id: e.id,
        source: e.source,
        target: e.target,
        type: gate ? 'gated' : 'smoothstep',
        label: edgeCaption(e.edge) ?? undefined,
        ariaLabel: edgeName(e.edge),
        style: edgeStyle(e.kind),
        markerEnd: { type: MarkerType.ArrowClosed, color: edgeColours[e.kind] },
        labelStyle: { fill: 'var(--color-foreground)', fontSize: 11 },
        labelBgStyle: { fill: 'var(--color-card)' },
        focusable: false,
        selectable: false,
        deletable: false,
        className: `edge-${e.kind}`,
        data: { kind: e.kind, gateStyle: gate?.status?.style ?? null },
      }
    })
  }, [layout, runData])
  return (
    <div
      role="group"
      aria-label={label}
      aria-describedby={describedBy}
      className="w-full overflow-hidden rounded-md border border-border bg-background"
      style={{ height: Math.min(560, Math.max(240, layout.height + 96)), ...themeVariables }}
      data-testid="run-graph-canvas"
    >
      <ReactFlow
        nodes={nodes}
        edges={edges}
        nodeTypes={nodeTypes}
        edgeTypes={edgeTypes}
        forceColorMode={theme}
        fitView
        fitViewOptions={{ padding: 0.08 }}
        minZoom={0.2}
        maxZoom={1.5}
        nodesDraggable={false}
        nodesConnectable={false}
        nodesFocusable={false}
        edgesFocusable={false}
        elementsSelectable={false}
        zoomOnScroll={false}
        zoomOnDoubleClick={false}
        preventScrolling={false}
        disableKeyboardA11y
        attributionPosition="bottom-left"
      >
        <Controls showInteractive={false} position="bottom-right" />
      </ReactFlow>
    </div>
  )
}
