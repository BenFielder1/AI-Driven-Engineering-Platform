import { useEffect, useState, type ReactNode } from 'react'

import { SegmentIndicator } from '../../components/brand/segment-indicator'
import type { RunWord } from '../../components/brand/segment-states'
import { StatusWord } from '../../components/shared/status-badge'
import type { DefinitionGraph, PipelineDefinition, PipelineRun, RunStage } from '../api/types'
import { cachedShareText, totalCostText } from '../../components/shared/run-usage'
import { formatDuration, formatNumber } from '../../lib/format'
import { engineRunStatus } from '../../lib/status'
import { definitionLabels } from '../labels'
import { DateTime } from '../../components/shared/date-time'

/**
 * FR-300: a run's generic status as text (colour is decorative). FR-565: the §4.127 word; `canAct` (the viewer may
 * decide its gate or supply its input) makes a waiting run read "Waiting for you", filled.
 */
export function RunStatusBadge({ status, canAct = false }: { status: PipelineRun['status']; canAct?: boolean }) {
  return <StatusWord status={engineRunStatus(status, canAct)} />
}

/**
 * §4.126: the indicator's `n` (the graph's stage nodes, not start or end; top-level stages, as the stage table lists)
 * and `c` (those stages completed or skipped, capped at `n`). `n` is undefined until the graph loads (the loader shows).
 */
export function runProgress(graph: DefinitionGraph | undefined, stages: readonly RunStage[] | undefined): { n: number | undefined; c: number } {
  if (!graph) {
    return { n: undefined, c: 0 }
  }
  const ids = new Set(graph.nodes.filter((node) => node.kind !== 'end' && node.groupId == null).map((node) => node.id))
  const c = (stages ?? []).filter((s) => ids.has(s.id) && (s.state === 'completed' || s.state === 'skipped')).length
  return { n: ids.size, c: Math.min(c, ids.size) }
}

const ENDED: ReadonlySet<PipelineRun['status']> = new Set(['completed', 'failed', 'cancelled'])

/** Now, ticking every 15 s while the run is live (an ended run's elapsed time is fixed). */
function useNow(live: boolean): number {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    if (!live) {
      return undefined
    }
    const timer = setInterval(() => {
      setNow(Date.now())
    }, 15_000)
    return () => {
      clearInterval(timer)
    }
  }, [live])
  return now
}

/** Elapsed: start to completion, or to now while the run is live. */
export function runElapsedMs(run: Pick<PipelineRun, 'startedAt' | 'completedAt'>, now: number): number {
  const end = run.completedAt ? Date.parse(run.completedAt) : now
  return Math.max(0, end - Date.parse(run.startedAt))
}

function Fact({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs text-muted-foreground">{term}</dt>
      <dd className="mt-0.5 break-words tabular-nums">{children}</dd>
    </div>
  )
}

/**
 * FR-306, FR-575: the run's summary in its header: the §4.126 indicator and the §4.127 status, the pipeline title, the
 * current stage (its definition title), the elapsed time, tokens and cost where recorded (the run has agent runs or
 * spend; FR-605: the cached split, and a note when some runs' cost is unknown), the start time, checkpoint and the
 * pinned definition's short hash. The approval mode a run was started with isn't in the run's API, so the header has no
 * approval-mode display (logged for 1.1.0).
 */
export function RunSummary({
  run,
  definition,
  graph,
  stages,
  canAct = false,
}: {
  run: PipelineRun
  definition: PipelineDefinition | undefined
  /** FR-449: the pinned definition's graph, for the indicator's stage count. */
  graph?: DefinitionGraph | undefined
  stages?: readonly RunStage[] | undefined
  /** FR-565: the viewer can decide the run's gate or supply its input. */
  canAct?: boolean
}) {
  const labels = definitionLabels(definition)
  const stage = run.currentStageTitle ?? labels.stage(run.currentStage)
  const status = engineRunStatus(run.status, canAct)
  const { n, c } = runProgress(graph, stages)
  const now = useNow(!ENDED.has(run.status))
  const unknownRuns = run.costUnknownRuns ?? 0
  const recorded = run.agentRuns > 0 || run.tokens > 0 || run.cost > 0 || unknownRuns > 0
  const cost = totalCostText(run.cost, unknownRuns)
  const share = cachedShareText(run.cachedShare)
  return (
    <section aria-labelledby="run-summary-title" className="flex flex-col gap-2" data-testid="run-summary">
      <div className="flex flex-wrap items-center gap-2">
        <SegmentIndicator n={n} c={c} word={status.word as RunWord} size={32} />
        <h4 id="run-summary-title" className="text-base">
          {definition?.title ?? run.pipelineTitle}
        </h4>
        <StatusWord status={status} />
      </div>
      <dl className="grid grid-cols-2 gap-x-4 gap-y-2 text-sm sm:grid-cols-4 lg:grid-cols-7">
        <Fact term="Current stage">{stage}</Fact>
        <Fact term="Elapsed">
          <span data-testid="run-elapsed">{formatDuration(runElapsedMs(run, now), { hours: true })}</span>
        </Fact>
        {recorded && (
          <>
            <Fact term="Tokens">
              {formatNumber(run.tokens)}
              <span className="block text-xs text-muted-foreground">
                {formatNumber(run.inputTokens)} in · {formatNumber(run.outputTokens)} out
              </span>
              {(run.cachedInputTokens ?? 0) + (run.cacheWriteTokens ?? 0) > 0 && (
                <span className="block text-xs text-muted-foreground" data-testid="run-cache-split">
                  {formatNumber(run.cachedInputTokens ?? 0)} cached · {formatNumber(run.cacheWriteTokens ?? 0)} written
                  {share && ` · ${share}`}
                </span>
              )}
            </Fact>
            <Fact term="Cost">
              <span data-testid="run-cost">{cost.value}</span>
              {cost.note && (
                <span className="block text-xs text-muted-foreground" data-testid="run-cost-note">
                  {cost.note}
                </span>
              )}
            </Fact>
          </>
        )}
        <Fact term="Started">
          <DateTime iso={run.startedAt} />
        </Fact>
        <Fact term="Checkpoint">{run.checkpoint}</Fact>
        <Fact term="Definition">
          {definition && <span>v{definition.version} · </span>}
          <code className="font-mono text-xs" title={run.definitionHash}>
            {run.hashShort}
          </code>
        </Fact>
      </dl>
    </section>
  )
}
