import type { ReactNode } from 'react'

import type { RunWord } from '../../components/brand/segment-states'
import { useRunFavicon } from '../../components/brand/use-run-favicon'
import { Panel } from '../../components/shared/panel'
import { engineRunStatus } from '../../lib/status'
import { useDefinitionGraph } from '../api/hooks'
import type { PipelineDefinition, PipelineRun, RunStage } from '../api/types'
import { FollowUps } from '../constructs/follow-ups'
import { definitionLabels } from '../labels'
import { RunSummary } from './run-summary'

/**
 * FR-575: the run header on every engine run page (a project's Runs page and an app's run page). It stays visible while
 * the page scrolls (sticky under the 64 px app header from the lg breakpoint; on small screens it would cover the
 * page) and shows the §4.127 status with the §4.126 indicator, the current
 * stage, the elapsed time, tokens and cost where recorded, and the page's run controls (`actions`). FR-553: while it is
 * mounted the tab's icon follows the run (§4.126), and leaving the page restores the default.
 *
 * The run's follow-ups (FR-363) show under it, outside the sticky part, so the header stays short.
 */
export function RunHeader({
  id,
  run,
  definition,
  stages,
  canAct,
  actions,
}: {
  /** The id of the header's (visually hidden) "Run" heading, which names its region. */
  id: string
  run: PipelineRun
  definition: PipelineDefinition | undefined
  stages: readonly RunStage[] | undefined
  /** FR-565: the viewer can decide the run's gate or supply its input. */
  canAct: boolean
  /** The run controls that exist on this page (Submit input, Cancel run, Replay). */
  actions?: ReactNode
}) {
  const graph = useDefinitionGraph(run.pipelineId, run.definitionHash)
  useRunFavicon(engineRunStatus(run.status, canAct).word as RunWord)
  const followUps = run.followUps ?? []
  return (
    <>
      <Panel
        role="region"
        aria-labelledby={id}
        data-testid="run-header"
        className="z-20 flex min-w-0 flex-col gap-3 p-4 lg:sticky lg:top-16 lg:flex-row lg:items-start lg:justify-between"
      >
        <h3 id={id} className="sr-only">
          Run
        </h3>
        <div className="min-w-0 flex-1">
          <RunSummary run={run} definition={definition} graph={graph.data} stages={stages} canAct={canAct} />
        </div>
        {actions && <div className="flex shrink-0 flex-wrap items-center gap-2">{actions}</div>}
      </Panel>
      {followUps.length > 0 && (
        <Panel className="min-w-0 p-4">
          <FollowUps followUps={followUps} labels={definitionLabels(definition)} headingId={`run-follow-ups-${run.id}`} />
        </Panel>
      )}
    </>
  )
}
