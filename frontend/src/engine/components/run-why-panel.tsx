import { WhyPanel, WhyRowsView, type WhyRows } from '../../components/shared/why-panel'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { usePipelineRun, useRunArtifacts, useRunArtifactVersion, useWholeRunTimeline } from '../api/hooks'
import type { PipelineDefinition, RunArtifactVersion, RunGate } from '../api/types'
import { formatPromptVersion, humanise } from '../format'
import { definitionLabels } from '../labels'
import { useArtifactFocus } from './artifact-focus'
import { engineArtifactWhy, type EngineWhy } from './run-why'

/** The run's whole timeline, in its own query (never the paged list's, which keeps its pages and live announcements). */
function useWholeTimeline(runId: string) {
  const timeline = useWholeRunTimeline(runId)
  return {
    items: timeline.data?.items ?? [],
    pending: timeline.isPending,
    error: timeline.isError ? timeline.error : null,
    retry: () => void timeline.refetch(),
  }
}

/** The derived rows as panel rows: inputs become buttons that open the version in the run's Artifacts section. */
function useRows(why: EngineWhy): WhyRows {
  const focus = useArtifactFocus()
  const open = focus.openArtifact
  return {
    ...(why.madeBy ? { madeBy: why.madeBy } : {}),
    inputs: why.inputs.map((input) => {
      const text = `${input.title} v${String(input.version)}`
      return {
        id: input.key,
        node: open ? (
          <button
            type="button"
            className="font-medium text-primary underline"
            onClick={() => {
              open(input.key, input.version)
            }}
          >
            {text}
          </button>
        ) : (
          text
        ),
      }
    }),
    checks: why.checks,
    ...(why.retries ? { retries: why.retries } : {}),
  }
}

function Rows({ why }: { why: EngineWhy }) {
  return <WhyRowsView rows={useRows(why)} />
}

/** FR-568: the rows for one version of a run's artefact (rendered only while the panel is open). */
export function EngineArtifactWhyRows({
  runId,
  version,
  definition,
}: {
  runId: string
  version: RunArtifactVersion
  definition: PipelineDefinition | undefined
}) {
  const timeline = useWholeTimeline(runId)
  const artifacts = useRunArtifacts(runId)
  const run = usePipelineRun(runId)
  if (timeline.error) {
    return <ErrorState error={timeline.error} onRetry={timeline.retry} title="What made this couldn't load" />
  }
  if (timeline.pending || artifacts.isPending) {
    return <LoadingState label="Loading what made this…" />
  }
  const why = engineArtifactWhy({
    version,
    items: timeline.items,
    definition,
    artifacts: artifacts.data,
    run: run.data,
    labels: definitionLabels(definition),
  })
  return <Rows why={why} />
}

/** FR-568 on an artefact view: the Why panel for the version shown. */
export function EngineArtifactWhy({
  runId,
  version,
  definition,
  label,
}: {
  runId: string
  version: RunArtifactVersion
  definition: PipelineDefinition | undefined
  label: string
}) {
  return (
    <WhyPanel label={label}>
      <EngineArtifactWhyRows runId={runId} version={version} definition={definition} />
    </WhyPanel>
  )
}

/** The gated version, loaded, then its rows. */
function GatedVersionRows({ gate, definition }: { gate: RunGate; definition: PipelineDefinition | undefined }) {
  const version = useRunArtifactVersion(gate.runId, gate.artifactKey, gate.artifactVersion)
  if (version.isPending) {
    return <LoadingState label="Loading what made this…" />
  }
  if (version.isError) {
    return <ErrorState error={version.error} onRetry={() => void version.refetch()} title="What made this couldn't load" />
  }
  return <EngineArtifactWhyRows runId={gate.runId} version={version.data} definition={definition} />
}

/** A gate on a tool call or external payload: the agent run that asked for it. */
function AgentRunRows({ runId, agentRunId }: { runId: string; agentRunId: string }) {
  const timeline = useWholeTimeline(runId)
  if (timeline.error) {
    return <ErrorState error={timeline.error} onRetry={timeline.retry} title="What made this couldn't load" />
  }
  if (timeline.pending) {
    return <LoadingState label="Loading what made this…" />
  }
  const item = timeline.items.find((i) => i.kind === 'agent_run' && i.agentRunId === agentRunId)
  const rows: WhyRows = item
    ? {
        madeBy: {
          kind: 'agent',
          role: humanise(item.agentKey ?? 'agent'),
          model: item.model ?? null,
          promptVersion: item.promptVersion ? formatPromptVersion(item.promptVersion) : null,
        },
      }
    : {}
  return <WhyRowsView rows={rows} />
}

/**
 * FR-568 on a gate card: the Why of the artefact version the gate decides on, or, for a tool call or external payload,
 * the agent run that asked for it. Collapsed; nothing loads until it is opened.
 */
export function EngineGateWhy({ gate, definition, label }: { gate: RunGate; definition: PipelineDefinition | undefined; label: string }) {
  const agentRunId = gate.payload?.agentRunId ?? null
  return (
    <WhyPanel label={label}>
      {gate.artifactKey && gate.artifactVersion !== null ? (
        <GatedVersionRows gate={gate} definition={definition} />
      ) : agentRunId ? (
        <AgentRunRows runId={gate.runId} agentRunId={agentRunId} />
      ) : (
        <WhyRowsView rows={{}} />
      )}
    </WhyPanel>
  )
}
