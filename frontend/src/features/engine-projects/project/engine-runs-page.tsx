import type { ReactNode } from 'react'

import { buttonClasses } from '../../../components/ui/button-classes'
import type { PipelineDefinition, PipelineRun, RunGate } from '../../../engine/api/types'
import { RunGraph } from '../../../engine/canvas/run-graph'
import { PipelineView } from '../../../engine/pages/pipeline-view'
import { ReplayView } from '../../../engine/pages/replay-view'
import { Link, useNavigate } from '../../../lib/navigation'
import { engineRoutes, useEngineProject } from './engine-project-access'

/**
 * FR-450: the run graph beside the timeline (FR-570); the stage table stays as its keyboard and screen-reader
 * alternative. FR-556: its gated edges show "Waiting for you" for the gates the viewer may decide.
 */
const runGraphSlot: (run: PipelineRun, definition: PipelineDefinition | undefined, canAct: (gate: RunGate) => boolean) => ReactNode = (
  run,
  _definition,
  canAct,
) => <RunGraph run={run} canAct={canAct} />

/**
 * /engine/:id/runs and /engine/:id/runs/:runId (FR-446): the engine's run view for this project, with the current run
 * in the path (the newest when absent). Start run offers only the pack's pipelines (FR-451, via the layout's scope).
 * Project artifacts show below the run (SPEC §3.0, FR-372) as well as on their own page; Triggers have their own page.
 */
export function EngineRunsPage({ runId }: { runId: string | undefined }) {
  const { project, access } = useEngineProject()
  const navigate = useNavigate()
  const params = (id: string) => ({ id: project.id, runId: id })
  return (
    <PipelineView
      projectId={project.id}
      access={access}
      runId={runId}
      title="Runs"
      emptyDescription="Start one with Start run. Its stages, gates, timeline and artifacts show here."
      documentTitle={`Runs · ${project.name}`}
      sections={{ triggers: false }}
      runGraph={runGraphSlot}
      onRunChange={(id) => {
        void navigate({ to: engineRoutes.run, params: params(id), replace: runId !== undefined })
      }}
      runLink={(id, label) => (
        <Link to={engineRoutes.run} params={params(id)} className={buttonClasses('secondary')}>
          {label}
        </Link>
      )}
      replayLink={(id) => (
        <Link to={engineRoutes.replay} params={params(id)} className={buttonClasses('secondary')}>
          Replay this run
        </Link>
      )}
    />
  )
}

/** /engine/:id/runs/:runId/replay (FR-446): step through one run's timeline. */
export function EngineReplayPage({ runId }: { runId: string }) {
  const { project } = useEngineProject()
  return (
    <ReplayView
      projectId={project.id}
      runId={runId}
      documentTitle={`Replay · ${project.name}`}
      backLink={
        <Link to={engineRoutes.run} params={{ id: project.id, runId }} className={buttonClasses('secondary')}>
          Back to the run
        </Link>
      }
    />
  )
}
