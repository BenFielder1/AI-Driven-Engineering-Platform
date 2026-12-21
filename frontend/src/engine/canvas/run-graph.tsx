import { lazy, Suspense, useId, useMemo, useState } from 'react'

import { EmptyState, ErrorState, LoadingState } from '../../components/ui/states'
import { cn } from '../../lib/utils'
import { useDefinitionGraph, useRunGates, useRunStages } from '../api/hooks'
import type { DefinitionGraph, PipelineRun, RunGate } from '../api/types'
import { Section } from '../pages/run-states'
import { layoutGraph } from './graph-layout'
import { BuiltInNamesContext, useBuiltInNames, useGraphBuiltIns } from './built-in-names'
import { NodeContent, nodeLabel } from './node-content'
import { nodeRunData, outlineRows, type NodeRunData } from './node-state'
import { useStageFocus } from './stage-focus'

// Loaded on demand: only pages that draw a graph load @xyflow/react (SPEC §7, the `/` first-load budget).
const FlowCanvas = lazy(() => import('./flow-canvas'))

/** FR-450: Graph or List, remembered per browser. */
export type GraphViewMode = 'graph' | 'list'
export const GRAPH_VIEW_STORAGE_KEY = 'tevrin.engine.graph-view'

function readViewMode(): GraphViewMode {
  try {
    return globalThis.localStorage.getItem(GRAPH_VIEW_STORAGE_KEY) === 'list' ? 'list' : 'graph'
  } catch {
    return 'graph'
  }
}

function useViewMode(): [GraphViewMode, (mode: GraphViewMode) => void] {
  const [mode, setMode] = useState<GraphViewMode>(readViewMode)
  const choose = (next: GraphViewMode) => {
    try {
      globalThis.localStorage.setItem(GRAPH_VIEW_STORAGE_KEY, next)
    } catch {
      // Storage unavailable: the choice lasts for this page only.
    }
    setMode(next)
  }
  return [mode, choose]
}

function ViewToggle({ mode, onChange }: { mode: GraphViewMode; onChange: (mode: GraphViewMode) => void }) {
  const button = (value: GraphViewMode, text: string) => (
    <button
      type="button"
      aria-pressed={mode === value}
      onClick={() => {
        onChange(value)
      }}
      className={cn(
        'min-h-8 rounded-md border border-border px-3 text-sm',
        mode === value ? 'bg-primary text-primary-foreground' : 'bg-card hover:bg-muted',
      )}
    >
      {text}
    </button>
  )
  return (
    <div role="group" aria-label="Show the stages as" className="flex gap-2">
      {button('graph', 'Graph')}
      {button('list', 'List')}
    </div>
  )
}

const indent = ['', 'pl-6', 'pl-12', 'pl-16'] as const

/**
 * FR-450: the graph as a list in the layout's reading order (columns left to right, each group's members under it),
 * with the same data as the nodes. Each stage is a button that picks it, so every node is reachable by keyboard.
 */
export function StageOutline({
  graph,
  runData,
  pickedStageId,
  onPick,
  label,
}: {
  graph: DefinitionGraph
  runData: ReadonlyMap<string, NodeRunData> | null
  pickedStageId: string | null
  onPick: ((stageId: string) => void) | null
  label: string
}) {
  const builtIns = useGraphBuiltIns()
  const rows = useMemo(() => outlineRows(layoutGraph(graph)), [graph])
  return (
    <ol aria-label={label} className="flex flex-col gap-1" data-testid="run-graph-list">
      {rows.map(({ node, depth, lane }) => {
        const data = runData?.get(node.id) ?? null
        const picked = pickedStageId !== null && node.stageId === pickedStageId && node.groupId !== node.stageId
        const body = (
          <>
            {lane && <span className="text-xs text-muted-foreground">{lane}</span>}
            <NodeContent node={node} data={data} />
          </>
        )
        return (
          <li key={node.id} className={indent[Math.min(depth, 3)]} data-node-id={node.id}>
            {onPick && node.stageId ? (
              <button
                type="button"
                aria-label={nodeLabel(node, data, builtIns)}
                aria-pressed={picked}
                onClick={() => {
                  if (node.stageId) {
                    onPick(node.stageId)
                  }
                }}
                className={cn(
                  'flex w-full flex-col items-start gap-0.5 rounded-md border border-border px-3 py-2 hover:bg-muted',
                  picked && 'ring-2 ring-ring',
                )}
              >
                {body}
              </button>
            ) : (
              <div className="flex flex-col gap-0.5 rounded-md border border-border/60 px-3 py-2">{body}</div>
            )}
          </li>
        )
      })}
    </ol>
  )
}

/** The loaded graph in the chosen view, or its loading, error and empty states. */
/** What GraphBody draws: a graph query, or (FR-626) a graph the page already has. */
type GraphSource = Pick<ReturnType<typeof useDefinitionGraph>, 'data' | 'isPending' | 'isError' | 'error'> & { refetch: () => unknown }

function GraphBody({
  query,
  runData,
  mode,
  pickable,
  title,
}: {
  query: GraphSource
  runData: ReadonlyMap<string, NodeRunData> | null
  mode: GraphViewMode
  pickable: boolean
  title: string
}) {
  const focus = useStageFocus()
  const hintId = useId()
  // FR-622: stages bound to an official built-in show as locked parts.
  const builtIns = useBuiltInNames()
  const layout = useMemo(() => (query.data ? layoutGraph(query.data) : null), [query.data])
  if (query.isPending) {
    return <LoadingState label="Loading the graph…" />
  }
  if (query.isError) {
    return <ErrorState error={query.error} onRetry={() => void query.refetch()} title="The graph couldn't load" />
  }
  if (!query.data || !layout || layout.nodes.length === 0) {
    return <EmptyState title="Nothing to draw">This pipeline has no stages.</EmptyState>
  }
  const onPick = pickable ? focus.focusStage : null
  if (mode === 'list') {
    return (
      <BuiltInNamesContext value={builtIns}>
        <StageOutline graph={query.data} runData={runData} pickedStageId={focus.stageId} onPick={onPick} label={`${title}, in order`} />
      </BuiltInNamesContext>
    )
  }
  return (
    <BuiltInNamesContext value={builtIns}>
      <div className="flex flex-col gap-2">
        <p id={hintId} className="text-xs text-muted-foreground">
          {pickable
            ? 'Select a stage to show only its timeline entries and open its artifact. List shows the same stages as text.'
            : 'List shows the same stages as text.'}
        </p>
        <Suspense fallback={<LoadingState label="Loading the graph…" />}>
          <FlowCanvas layout={layout} runData={runData} pickedStageId={focus.stageId} onPick={onPick} label={title} describedBy={hintId} />
        </Suspense>
      </div>
    </BuiltInNamesContext>
  )
}

/**
 * FR-450: the Runs page's run graph: the run's pinned definition as a FR-449 graph, each node showing its stage's state,
 * entries and pending gate from the run, stage and gate queries the stage table reads (so live updates reach both).
 * Picking a stage filters the timeline to its entries (FR-570) and opens its artifact. Graph or List, remembered per
 * browser. FR-556: an edge into a gated stage shows the gate's gap and §4.127 state; `canAct` says which gates the viewer
 * may decide here ("Waiting for you"; default none).
 */
export function RunGraph({ run, canAct }: { run: PipelineRun; canAct?: (gate: RunGate) => boolean }) {
  const [mode, setMode] = useViewMode()
  const graph = useDefinitionGraph(run.pipelineId, run.definitionHash)
  const stages = useRunStages(run.id)
  const gates = useRunGates(run.id)
  const runData = useMemo(
    () =>
      graph.data && stages.data
        ? nodeRunData(graph.data, { run, stages: stages.data, gates: gates.data ?? [], ...(canAct ? { canAct } : {}) })
        : null,
    [graph.data, stages.data, gates.data, run, canAct],
  )
  return (
    <Section id="pipeline-graph" title="Run graph" actions={<ViewToggle mode={mode} onChange={setMode} />}>
      <GraphBody query={graph} runData={runData} mode={mode} pickable title="Run graph" />
    </Section>
  )
}

/** FR-451: a pipeline's read-only graph (definition only, no run), for the Pack page. */
export function DefinitionGraphView({ pipelineId, hash, title }: { pipelineId: string; hash: string; title: string }) {
  const [mode, setMode] = useViewMode()
  const graph = useDefinitionGraph(pipelineId, hash)
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h4 className="label text-muted-foreground">Graph</h4>
        <ViewToggle mode={mode} onChange={setMode} />
      </div>
      <GraphBody query={graph} runData={null} mode={mode} pickable={false} title={`${title} graph`} />
    </div>
  )
}

/**
 * FR-626: a graph the page already holds (the Pack page summary's), read-only, with the same Graph or List toggle.
 * `graph` is `null` when the pipeline doesn't compile.
 */
export function StaticGraphView({ graph, title, headingLevel = 4 }: { graph: DefinitionGraph | null; title: string; headingLevel?: 4 | 5 }) {
  const [mode, setMode] = useViewMode()
  const source = useMemo<GraphSource>(
    () => ({ data: graph ?? undefined, isPending: false, isError: false, error: null, refetch: () => undefined }),
    [graph],
  )
  const Heading = headingLevel === 5 ? 'h5' : 'h4'
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Heading className="label text-muted-foreground">Graph</Heading>
        <ViewToggle mode={mode} onChange={setMode} />
      </div>
      {graph ? (
        <GraphBody query={source} runData={null} mode={mode} pickable={false} title={`${title} graph`} />
      ) : (
        <p className="text-sm text-muted-foreground">The graph shows once the pipeline compiles.</p>
      )}
    </div>
  )
}
