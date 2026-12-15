import { useCallback, type ReactNode } from 'react'

import { EmptyState as PageEmptyState } from '../../components/shared/empty-state'
import { Alert } from '../../components/ui/alert'
import { SelectField } from '../../components/ui/select-field'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { useDocumentTitle } from '../../lib/use-document-title'
import { usePipelineDefinition, usePipelineRun, usePipelineRuns, useRunGates, useRunStages } from '../api/hooks'
import type { PipelineDefinition, PipelineRun, RunGate } from '../api/types'
import { StageFocusProvider } from '../canvas/stage-focus'
import { PromptComparison } from '../components/prompt-comparison'
import { ArtifactFocusProvider } from '../components/artifact-focus'
import { decidableOnRun, listRunCanAct, RunDecidedGates, RunGates, runCanAct } from '../components/run-gates'
import { RunFailure } from '../components/run-failure'
import { RunHeader } from '../components/run-header'
import { PipelineFeedback } from '../feedback/pipeline-feedback'
import { OutcomesPanel } from '../outcomes/outcomes-panel'
import { ProjectArtifactsSection } from '../project-artifacts/project-artifacts-section'
import { canDecideGates, canManageTriggers, canStartRuns, noAccess, type PipelineAccess } from '../run-control/access'
import { canSubmitInput, StartRunAction, SubmitInputAction } from '../run-control/run-control-actions'
import { TriggersSection } from '../triggers/triggers-section'
import { RunAgents } from '../components/run-agents'
import { RunArtifacts } from '../components/run-artifacts'
import { RunTimeline } from '../components/run-timeline'
import { StageList } from '../components/stage-list'
import { formatDateTime } from '../../lib/format'
import { definitionLabels } from '../labels'
import { engineRunStatus } from '../../lib/status'
import { usePipelineLive } from '../live/live-bus'
import { LoadFailure, RunNotFound, Section } from './run-states'

export interface PipelineViewProps {
  projectId: string
  /** The run picked in the URL; the newest run when absent. An unknown run shows "Run not found". */
  runId: string | undefined
  onRunChange: (runId: string) => void
  /** The host's link to the replay of a run (routing belongs to the host). */
  replayLink: (runId: string) => ReactNode
  /** The host's link to the Pipeline tab showing a run, labelled `label`. */
  runLink: (runId: string, label: string) => ReactNode
  documentTitle: string
  /**
   * The viewer's effective project role and user id, from the host (FR-362, FR-365, FR-366). Start run, Submit input,
   * adding and deleting feedback and the Triggers section show only for the roles SPEC §2 allows; without it, none do.
   */
  access?: PipelineAccess
  /** The page's h2 (default "Pipeline"; an engine project's Runs page says "Runs"). */
  title?: string
  /** The empty state's sentence when the project has no runs. */
  emptyDescription?: string
  /**
   * FR-450 slot: what the host draws for the run on screen (M88's run graph), beside the timeline (FR-570). The stage
   * table stays as its keyboard and screen-reader alternative. Nothing is drawn without it. `canAct` says which of the
   * run's gates the viewer may decide here (FR-556, FR-565).
   */
  runGraph?: (run: PipelineRun, definition: PipelineDefinition | undefined, canAct: (gate: RunGate) => boolean) => ReactNode
  /** Leave out sections the host shows on pages of their own (an engine project has Project artifacts and Triggers pages). */
  sections?: { projectArtifacts?: boolean; triggers?: boolean }
}

const defaultEmptyDescription =
  "A run starts when the project's pipeline does, or with Start run. Its stages, timeline and artifacts show here."

/** FR-565: the picker's word follows the viewer's project-level "can act" (the run's own page refines it below). */
const runOption = (run: PipelineRun, access: PipelineAccess) =>
  `${run.pipelineTitle} · started ${formatDateTime(run.startedAt)} · ${engineRunStatus(run.status, listRunCanAct(run.status, access)).word}`

function RunDetail({
  projectId,
  listed,
  replayLink,
  access,
  runGraph,
}: {
  projectId: string
  listed: PipelineRun
  replayLink: (runId: string) => ReactNode
  access: PipelineAccess
  runGraph: PipelineViewProps['runGraph']
}) {
  // The run's own query: live `pipelineRunUpdated` messages land here.
  const detail = usePipelineRun(listed.id)
  const run = detail.data ?? listed
  const definition = usePipelineDefinition(run.pipelineId, run.definitionHash)
  const stages = useRunStages(run.id)
  const gates = useRunGates(run.id)
  const labels = definitionLabels(definition.data, gates.data)
  // FR-571: only what this viewer can do here (Start run is for Contributors and Owners, FR-362).
  const restart = canStartRuns(access)
    ? 'Start a new run with Start run, at the top of the page.'
    : 'A project Contributor or Owner can start a new run.'
  const runActs = runCanAct(run, gates.data, definition.data, access, canSubmitInput(run, definition.data, access))
  // FR-556, FR-565: the gates this viewer may decide on this page (the run graph's "Waiting for you").
  const gateCanAct = useCallback(
    (gate: RunGate) => gate.status === 'pending' && canDecideGates(access) && decidableOnRun(gate, definition.data),
    [access, definition.data],
  )
  const graph = runGraph?.(run, definition.data, gateCanAct)
  const timeline = (
    <Section id="pipeline-timeline" title="Timeline">
      <RunTimeline
        runId={run.id}
        labels={labels}
        run={run}
        canAct={runActs}
        definition={definition.data}
        fallbackStep={`Check the stage’s inputs and settings. ${restart}`}
      />
    </Section>
  )

  return (
    // FR-450: a stage picked in the run graph focuses its timeline entries and artifact; FR-568: a Why panel's input
    // opens that version in the Artifacts section.
    <StageFocusProvider>
      <ArtifactFocusProvider>
        <div className="flex flex-col gap-4">
          {definition.isError && (
            <Alert tone="warning" title="The pipeline definition couldn't load">
              <p>Stage and artifact names show as keys until it loads.</p>
            </Alert>
          )}
          {/* FR-575: the sticky run header with the run's controls. */}
          <RunHeader
            id="pipeline-run"
            run={run}
            definition={definition.data}
            stages={stages.data}
            canAct={runActs}
            actions={
              <>
                <SubmitInputAction run={run} definition={definition.data} access={access} />
                {replayLink(run.id)}
              </>
            }
          />
          {/* FR-571: a failed run says what happened, what Tevrin did and what you can do. */}
          <RunFailure run={run} labels={labels} definition={definition.data} restart={restart} />
          {/* FR-446: the run's pending gates, decided here by an Owner. */}
          <RunGates runId={run.id} definition={definition.data} access={access} />
          {/* FR-567: decided gates with who decided, when and the comment. */}
          <RunDecidedGates runId={run.id} definition={definition.data} access={access} />
          <OutcomesPanel run={run} definition={definition.data} access={access} />
          {/* FR-570: the timeline to the right of the run graph at 1280 px and wider, below it on narrower screens. */}
          {graph ? (
            <div className="grid gap-4 xl:grid-cols-[minmax(0,1fr)_minmax(22rem,28rem)] xl:items-start">
              <div className="min-w-0">{graph}</div>
              {timeline}
            </div>
          ) : (
            timeline
          )}
          <Section id="pipeline-stages" title="Stages">
            {stages.isPending ? (
              <LoadingState label="Loading stages…" />
            ) : stages.isError ? (
              <ErrorState error={stages.error} onRetry={() => void stages.refetch()} title="The stages couldn't load" />
            ) : (
              <StageList stages={stages.data} definition={definition.data} />
            )}
          </Section>
          {/* FR-569: a role card per agent, marked Working or Waiting while its stage is active. */}
          <Section id="pipeline-agents" title="Agents">
            <RunAgents runId={run.id} definition={definition.data} stages={stages.data} gates={gates.data} canAct={gateCanAct} />
          </Section>
          <Section id="pipeline-artifacts" title="Artifacts">
            <RunArtifacts runId={run.id} definition={definition.data} />
          </Section>
          <Section id="pipeline-prompts" title="Prompt versions">
            <PromptComparison pipelineId={run.pipelineId} projectId={projectId} />
          </Section>
        </div>
      </ArtifactFocusProvider>
    </StageFocusProvider>
  )
}

/**
 * FR-306 Pipeline tab: a run picker (newest first), the run summary, its stage list, timeline and artifacts, and the
 * pipeline's prompt versions. Everything is rendered from the run's definition and data (FR-305), so any pipeline
 * renders here unchanged. States: loading, empty ("No runs yet"), error and not found. 0.8.0: Start run and Submit
 * input (FR-362), Feedback (FR-365) and Triggers (FR-366), each shown only to the roles `access` allows. 0.9.0: Project
 * artifacts (FR-372), for the source-of-truth artifacts the pipelines declare.
 */
export function PipelineView({
  projectId,
  runId,
  onRunChange,
  replayLink,
  runLink,
  documentTitle,
  access = noAccess,
  title = 'Pipeline',
  emptyDescription = defaultEmptyDescription,
  runGraph,
  sections = {},
}: PipelineViewProps) {
  useDocumentTitle(documentTitle)
  usePipelineLive(projectId)
  const runs = usePipelineRuns(projectId)

  let body: ReactNode
  let shownPipelineId: string | undefined
  if (runs.isPending) {
    body = <LoadingState label="Loading runs…" />
  } else if (runs.isError) {
    body = <LoadFailure error={runs.error} onRetry={() => void runs.refetch()} title="The pipeline runs couldn't load" />
  } else if (runs.data.length === 0) {
    body = (
      <PageEmptyState
        variant="not_started"
        headingLevel={3}
        title="No runs yet"
        description={emptyDescription}
        // FR-573: the empty state starts something real, so Start run sits here while there are no runs.
        action={<StartRunAction projectId={projectId} access={access} onStarted={onRunChange} />}
      />
    )
  } else if (runId !== undefined && !runs.data.some((r) => r.id === runId)) {
    // An unknown `?run=` (removed, or of another project) says so rather than silently showing another run.
    const latest = runs.data[0]
    body = <RunNotFound action={latest && runLink(latest.id, 'Show the latest run')} />
  } else {
    const selected = runs.data.find((r) => r.id === runId) ?? runs.data[0]
    shownPipelineId = selected?.pipelineId
    body = selected && (
      <div className="flex flex-col gap-4">
        <SelectField
          label="Run"
          className="max-w-xl"
          value={selected.id}
          onChange={(e) => {
            onRunChange(e.target.value)
          }}
        >
          {runs.data.map((run) => (
            <option key={run.id} value={run.id}>
              {runOption(run, access)}
            </option>
          ))}
        </SelectField>
        <RunDetail
          key={selected.id}
          projectId={projectId}
          listed={selected}
          replayLink={replayLink}
          access={access}
          runGraph={runGraph}
        />
      </div>
    )
  }

  return (
    <section aria-labelledby="pipeline-title" className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id="pipeline-title" className="text-xl">
          {title}
        </h2>
        {/* FR-573: one Start run at a time: in the empty state without runs, here once they've loaded (or failed to). */}
        {!runs.isPending && !(runs.isSuccess && runs.data.length === 0) && (
          <StartRunAction projectId={projectId} access={access} onStarted={onRunChange} />
        )}
      </div>
      {body}
      {sections.projectArtifacts !== false && <ProjectArtifactsSection projectId={projectId} access={access} />}
      <Section id="pipeline-feedback" title="Feedback">
        <PipelineFeedback projectId={projectId} access={access} defaultPipelineId={shownPipelineId} />
      </Section>
      {sections.triggers !== false && canManageTriggers(access) && (
        <Section id="pipeline-triggers" title="Triggers">
          <TriggersSection projectId={projectId} />
        </Section>
      )}
    </section>
  )
}
