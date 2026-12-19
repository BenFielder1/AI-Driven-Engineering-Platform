import { PageHeader } from '../../components/shared/page-header'
import { SkeletonPage } from '../../components/shared/skeletons'
import { Alert } from '../../components/ui/alert'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { usePipelineDefinition, usePipelineRun, useRunGates, useRunStages } from '../../engine/api/hooks'
import type { PipelineRun } from '../../engine/api/types'
import { StageFocusProvider } from '../../engine/canvas/stage-focus'
import { RunGraph } from '../../engine/canvas/run-graph'
import { ArtifactFocusProvider } from '../../engine/components/artifact-focus'
import { RunArtifacts } from '../../engine/components/run-artifacts'
import { RunFailure } from '../../engine/components/run-failure'
import { RunGates } from '../../engine/components/run-gates'
import { RunHeader } from '../../engine/components/run-header'
import { RunTimeline } from '../../engine/components/run-timeline'
import { StageList } from '../../engine/components/stage-list'
import { definitionLabels } from '../../engine/labels'
import { usePipelineLive } from '../../engine/live/live-bus'
import { OutcomesPanel } from '../../engine/outcomes/outcomes-panel'
import { LoadFailure, RunNotFound, Section } from '../../engine/pages/run-states'
import type { PipelineAccess } from '../../engine/run-control/access'
import { SubmitInputAction } from '../../engine/run-control/run-control-actions'
import { isApiError } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { useCurrentUser } from '../auth/auth-api'
import { useProjectLive } from '../live/use-project-live'
import { AppNotFound } from './app-detail-page'
import { AppRunAgentContent } from './app-run-agent-content'
import { AppRunGateDecisions, CancelAppRun } from './app-run-controls'
import { useAppWorkspaces, useOwnsApp, type AppWorkspace } from './app-runs-api'
import { useApp } from './apps-api'

function BackToRuns({ appId }: { appId: string }) {
  return (
    <Link to="/apps/$appId/runs" params={{ appId }} className={buttonClasses('secondary')}>
      Back to the runs
    </Link>
  )
}

/**
 * The run with the engine's own components (FR-500: "the same components as engine projects"): summary, gates (the
 * owner decides them: they are the workspace's Owner), outcomes, the run graph, stages, timeline, artifacts, Submit
 * input, Cancel run and the decided gates with an app's actor and label. Instead of the prompt comparison and the
 * replay, each agent run's input and output, hidden when the pack's content belongs to its publisher.
 */
function AppRunBody({ appId, run, workspace, access }: { appId: string; run: PipelineRun; workspace: AppWorkspace; access: PipelineAccess }) {
  usePipelineLive(run.projectId)
  useProjectLive(run.projectId)
  const detail = usePipelineRun(run.id)
  const current = detail.data ?? run
  const definition = usePipelineDefinition(current.pipelineId, current.definitionHash)
  const stages = useRunStages(current.id)
  const gates = useRunGates(current.id)
  const labels = definitionLabels(definition.data, gates.data)

  return (
    <StageFocusProvider>
      <ArtifactFocusProvider>
        <div className="flex flex-col gap-4">
          <p className="text-sm text-muted-foreground">
            Workflow <span className="font-medium text-foreground">{workspace.workflow}</span> · Subject{' '}
            <span className="font-mono text-foreground break-all">{workspace.subject}</span>
          </p>
          {definition.isError && (
            <Alert tone="warning" title="The pipeline definition couldn't load">
              <p>Stage and artifact names show as keys until it loads.</p>
            </Alert>
          )}
          {/* FR-575: the sticky run header. §4.127: an app's gates are the app's to decide, so it never reads "Waiting for you". */}
          <RunHeader
            id="app-run"
            run={current}
            definition={definition.data}
            stages={stages.data}
            canAct={false}
            actions={
              <>
                <SubmitInputAction run={current} definition={definition.data} access={access} projectKind="other" />
                <CancelAppRun appId={appId} run={current} />
              </>
            }
          />
          {/* FR-571: a failed run says what happened, what Tevrin did and what you can do. */}
          <RunFailure run={current} labels={labels} definition={definition.data} restart="Your app can start a new run through the API." />
          <RunGates runId={current.id} definition={definition.data} access={access} projectKind="other" />
          <AppRunGateDecisions runId={current.id} labels={labels} />
          <OutcomesPanel run={current} definition={definition.data} access={access} />
          {/* FR-570: the timeline to the right of the run graph at 1280 px and wider, below it on narrower screens. */}
          <div className="grid gap-4 xl:grid-cols-[minmax(0,1fr)_minmax(22rem,28rem)] xl:items-start">
            <div className="min-w-0">
              <RunGraph run={current} />
            </div>
            <Section id="app-run-timeline" title="Timeline">
              <RunTimeline
                runId={current.id}
                labels={labels}
                run={current}
                definition={definition.data}
                fallbackStep="Check the run’s inputs; your app can start a new run through the API."
              />
            </Section>
          </div>
          <Section id="app-run-stages" title="Stages">
            {stages.isPending ? (
              <LoadingState label="Loading stages…" />
            ) : stages.isError ? (
              <ErrorState error={stages.error} onRetry={() => void stages.refetch()} title="The stages couldn't load" />
            ) : (
              <StageList stages={stages.data} definition={definition.data} />
            )}
          </Section>
          <Section id="app-run-artifacts" title="Artifacts">
            <RunArtifacts runId={current.id} definition={definition.data} />
          </Section>
          <Section id="app-run-agents" title="Agent input and output">
            <AppRunAgentContent runId={current.id} stageTitle={labels.stage} />
          </Section>
        </div>
      </ArtifactFocusProvider>
    </StageFocusProvider>
  )
}

/** Loads the run and the app's workspaces; a run outside them (another app's, or a plain project's) is "Run not found". */
function AppRun({ appId, runId }: { appId: string; runId: string }) {
  const user = useCurrentUser()
  const run = usePipelineRun(runId)
  const workspaces = useAppWorkspaces(appId)
  const back = <BackToRuns appId={appId} />

  if (run.isPending || workspaces.isPending) {
    return <LoadingState label="Loading the run…" />
  }
  if (run.isError) {
    return <LoadFailure error={run.error} onRetry={() => void run.refetch()} title="The run couldn't load" action={back} />
  }
  if (workspaces.isError) {
    return <ErrorState error={workspaces.error} onRetry={() => void workspaces.refetch()} title="The run couldn't load" context="appRuns" />
  }
  const workspace = workspaces.data.find((w) => w.projectId === run.data.projectId)
  if (!workspace) {
    return <RunNotFound headingLevel={3} action={back} />
  }
  // The app's owner is the Owner of each of its workspaces (§4.112).
  return <AppRunBody appId={appId} run={run.data} workspace={workspace} access={{ role: 'owner', userId: user?.id ?? null }} />
}

/**
 * /apps/{id}/runs/{runId} (FR-500, SPEC §7): one of the app's runs, for its owner. Errors show as the API gives them
 * (only their code where the pack's content is hidden).
 */
export function AppRunDetailPage({ appId, runId }: { appId: string; runId: string }) {
  const app = useApp(appId)
  const owner = useOwnsApp(appId)

  if (app.isPending || owner.pending) {
    return <SkeletonPage />
  }
  if (app.isError) {
    if (isApiError(app.error, 'NOT_FOUND') || isApiError(app.error, 'FORBIDDEN')) {
      return <AppNotFound />
    }
    return <ErrorState error={app.error} onRetry={() => void app.refetch()} title="The app couldn't load" />
  }
  if (owner.error) {
    return <ErrorState error={owner.error} onRetry={owner.retry} title="The app couldn't load" />
  }
  return (
    <>
      <PageHeader title={`${app.data.name} run`} actions={<BackToRuns appId={appId} />} className="mb-6" />
      {owner.owns ? (
        <section aria-labelledby="app-run-title" className="flex flex-col gap-4">
          <h2 id="app-run-title" className="text-xl">
            Run details
          </h2>
          <AppRun appId={appId} runId={runId} />
        </section>
      ) : (
        <Alert tone="info" role="status" title="Only the app's owner sees its runs">
          <p>An app&apos;s runs and workspaces belong to the user who registered it.</p>
        </Alert>
      )}
    </>
  )
}
