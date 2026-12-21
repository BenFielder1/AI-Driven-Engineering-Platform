import type { ReactNode } from 'react'

import { buttonClasses } from '../../../components/ui/button-classes'
import { Badge } from '../../../components/ui/badge'
import { ErrorState, LoadingState } from '../../../components/ui/states'
import { usePipelineRuns, useRunGates } from '../../../engine/api/hooks'
import { useScopedPipelines } from '../../../engine/api/pipeline-scope'
import type { PipelineRun } from '../../../engine/api/types'
import { listRunCanAct } from '../../../engine/components/run-gates'
import { RunStatusBadge } from '../../../engine/components/run-summary'
import { usePipelineLive } from '../../../engine/live/live-bus'
import { Section } from '../../../engine/pages/run-states'
import { canStartRuns } from '../../../engine/run-control/access'
import { StartRunAction } from '../../../engine/run-control/run-control-actions'
import { formatDateTime } from '../../../lib/format'
import { Link, useNavigate } from '../../../lib/navigation'
import { useDocumentTitle } from '../../../lib/use-document-title'
import { UserPackCard } from '../../pack-builder/pack-summary'
import { engineRoutes, isOfficialPack, isUserPack, useEngineProject } from './engine-project-access'
import { LATEST_RUNS, nextStep } from './next-step'
import { DateTime } from '../../../components/shared/date-time'

function RunLink({ projectId, run, children }: { projectId: string; run: PipelineRun; children: ReactNode }) {
  return (
    <Link to={engineRoutes.run} params={{ id: projectId, runId: run.id }} className={buttonClasses('secondary')}>
      {children}
    </Link>
  )
}

function NextStepCard({ runs }: { runs: readonly PipelineRun[] }) {
  const { project, access } = useEngineProject()
  const navigate = useNavigate()
  const step = nextStep(runs)
  let text: string
  let action: ReactNode
  if (step.kind === 'start') {
    text = step.latest
      ? 'Every run has finished. Start another when you are ready.'
      : canStartRuns(access)
        ? 'No runs yet. Start one to run a pipeline of this pack.'
        : 'No runs yet. A Contributor or Owner can start one.'
    action = (
      <StartRunAction
        projectId={project.id}
        access={access}
        onStarted={(runId) => void navigate({ to: engineRoutes.run, params: { id: project.id, runId } })}
      />
    )
  } else {
    const waiting = { gate: 'is waiting on a gate decision', input: 'is waiting on input', running: 'is running' }[step.kind]
    text = `${step.run.pipelineTitle} (started ${formatDateTime(step.run.startedAt)}) ${waiting}.`
    action = (
      <RunLink projectId={project.id} run={step.run}>
        Open the run
      </RunLink>
    )
  }
  return (
    <Section id="engine-next-step" title="Next step" actions={action}>
      <p className="text-sm">{text}</p>
    </Section>
  )
}

function PackCard() {
  const { project } = useEngineProject()
  const pipelines = useScopedPipelines()
  if (isUserPack(project)) {
    // FR-452, FR-462: the project's own pack, with its builder pages and Export / Import.
    return <UserPackCard />
  }
  return (
    <Section
      id="engine-pack"
      title="Pack"
      actions={
        project.pack && (
          <Link to={engineRoutes.pack} params={{ id: project.id }} className={buttonClasses('secondary')}>
            View the pack
          </Link>
        )
      }
    >
      {project.pack ? (
        <div className="flex flex-col gap-2 text-sm">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-medium">{project.pack.title}</span>
            <Badge tone={project.pack.kind === 'official' ? 'info' : 'neutral'}>
              {project.pack.kind === 'official' ? 'Official pack' : 'Own pack'}
            </Badge>
          </div>
          {isOfficialPack(project) && (
            // FR-624: the project follows the official pack until its first saved change makes the copy.
            <p className="text-muted-foreground">
              Following the official pack as Tevrin updates it. Change it on the builder pages: your first saved change makes your own
              copy, and the original doesn&apos;t change.
            </p>
          )}
          {pipelines.isPending ? (
            <LoadingState label="Loading pipelines…" />
          ) : pipelines.isError ? (
            <ErrorState error={pipelines.error} onRetry={() => void pipelines.refetch()} title="The pipelines couldn't load" />
          ) : pipelines.data.length === 0 ? (
            <p className="text-muted-foreground">This pack has no pipelines yet.</p>
          ) : (
            <p className="text-muted-foreground">Pipelines: {pipelines.data.map((p) => p.title).join(', ')}</p>
          )}
        </div>
      ) : (
        <p className="text-sm text-muted-foreground">This project has no pack yet.</p>
      )}
    </Section>
  )
}

function LatestRuns({ runs }: { runs: readonly PipelineRun[] }) {
  const { project, access } = useEngineProject()
  return (
    <Section
      id="engine-latest-runs"
      title="Latest runs"
      actions={
        runs.length > 0 && (
          <Link to={engineRoutes.runs} params={{ id: project.id }} className={buttonClasses('secondary')}>
            All runs
          </Link>
        )
      }
    >
      {runs.length === 0 ? (
        <p className="text-sm text-muted-foreground">No runs yet. Start one.</p>
      ) : (
        <ul className="flex flex-col divide-y divide-border/60 text-sm">
          {runs.slice(0, LATEST_RUNS).map((run) => (
            <li key={run.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2 first:pt-0 last:pb-0">
              <Link to={engineRoutes.run} params={{ id: project.id, runId: run.id }} className="font-medium underline-offset-4 hover:underline">
                {run.pipelineTitle}
              </Link>
              {/* FR-565: "Waiting for you" when the viewer's role can act on what the run waits for. */}
              <RunStatusBadge status={run.status} canAct={listRunCanAct(run.status, access)} />
              <span className="text-muted-foreground">
                started <DateTime iso={run.startedAt} />
              </span>
            </li>
          ))}
        </ul>
      )}
    </Section>
  )
}

/** One run's pending gates, each linking to the run, where an Owner decides it (FR-446). */
function RunPendingGates({ projectId, run }: { projectId: string; run: PipelineRun }) {
  const gates = useRunGates(run.id)
  const pending = (gates.data ?? []).filter((g) => g.status === 'pending')
  if (gates.isPending) {
    return (
      <li className="py-2">
        <LoadingState label="Loading gates…" />
      </li>
    )
  }
  // A run whose gates failed to load still says it is waiting, so the gate isn't silently missing.
  const titles = gates.isError ? ['A gate'] : pending.map((g) => g.title)
  return (
    <>
      {titles.map((title, i) => (
        <li key={`${run.id}:${String(i)}`} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2 first:pt-0 last:pb-0">
          <Link to={engineRoutes.run} params={{ id: projectId, runId: run.id }} className="font-medium underline-offset-4 hover:underline">
            {title}
          </Link>
          <span className="text-muted-foreground">{run.pipelineTitle}</span>
        </li>
      ))}
    </>
  )
}

function PendingGates({ runs }: { runs: readonly PipelineRun[] }) {
  const { project } = useEngineProject()
  const waiting = runs.filter((r) => r.status === 'waiting_on_gate')
  return (
    <Section id="engine-pending-gates" title="Pending gates">
      {waiting.length === 0 ? (
        <p className="text-sm text-muted-foreground">No gates are waiting.</p>
      ) : (
        <ul aria-label="Pending gates" className="flex flex-col divide-y divide-border/60 text-sm">
          {waiting.map((run) => (
            <RunPendingGates key={run.id} projectId={project.id} run={run} />
          ))}
        </ul>
      )}
    </Section>
  )
}

/** /engine/:id (FR-446): the pack, the next step, the latest runs and the pending gates. */
export function EngineOverviewPage() {
  const { project } = useEngineProject()
  useDocumentTitle(project.name)
  usePipelineLive(project.id)
  const runs = usePipelineRuns(project.id)

  let body: ReactNode
  if (runs.isPending) {
    body = <LoadingState label="Loading runs…" />
  } else if (runs.isError) {
    body = <ErrorState error={runs.error} onRetry={() => void runs.refetch()} title="The runs couldn't load" />
  } else {
    body = (
      <>
        <NextStepCard runs={runs.data} />
        <div className="grid gap-4 lg:grid-cols-2">
          <LatestRuns runs={runs.data} />
          <PendingGates runs={runs.data} />
        </div>
      </>
    )
  }

  return (
    <section aria-labelledby="engine-overview-title" className="flex flex-col gap-4">
      <h2 id="engine-overview-title" className="text-xl">
        Overview
      </h2>
      <PackCard />
      {body}
    </section>
  )
}
