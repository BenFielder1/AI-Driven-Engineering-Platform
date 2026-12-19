import { WhyPanel, WhyRowsView, type WhyRows } from '../../components/shared/why-panel'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { Link } from '../../lib/navigation'
import { artifactTypeLabels, llmProviderLabels } from '../projects/labels'
import { agentLabel, isArtifactType, useRun, type AgentRunDetail } from '../runs/runs-api'
import { authorName } from './artifact-author'
import { useArtifactVersion, type Artifact, type ArtifactType } from './artifacts-api'

/**
 * FR-568 for a Build artefact version, from what the API records:
 * - **Made by:** the producing agent run (agent, model and provider, prompt version), or the person who wrote it.
 * - **Inputs used:** the agent run's input artefacts at their versions, linked to those versions.
 * - **Checks:** the version's non-blocking findings (FR-76 warnings), flagged with their messages.
 * - **Retries:** the agent run's attempts, when more than one, with its last error.
 * Assumptions aren't recorded, so there is no such row (logged for 1.1.0).
 */
export function buildArtifactWhy(projectId: string, artifact: Artifact, detail: AgentRunDetail | undefined): WhyRows {
  const run = detail?.run
  const madeBy: WhyRows['madeBy'] = run
    ? {
        kind: 'agent',
        role: agentLabel(run.agent),
        model: run.model,
        provider: llmProviderLabels[run.provider],
        promptVersion: run.promptVersion,
      }
    : artifact.author.user
      ? { kind: 'person', name: authorName(artifact.author) }
      : undefined
  return {
    ...(madeBy ? { madeBy } : {}),
    inputs: (run?.inputArtifacts ?? []).map((input) => ({
      id: `${input.key}@${String(input.version)}`,
      node: isArtifactType(input.key) ? (
        <Link
          to="/build/$projectId/artifacts/$type"
          params={{ projectId, type: input.key }}
          search={{ version: input.version }}
          className="font-medium text-primary underline"
        >
          {artifactTypeLabels[input.key]} v{input.version}
        </Link>
      ) : (
        <span>
          {input.key} v{input.version}
        </span>
      ),
    })),
    checks: artifact.warnings.map((w, i) => ({ id: `${w.code}-${String(i)}`, name: w.code, result: 'flagged' as const, findings: [w.message] })),
    ...(run && run.attempts > 1 ? { retries: { attempts: run.attempts, reasons: run.error ? [run.error] : [] } } : {}),
  }
}

function Rows({ projectId, artifact }: { projectId: string; artifact: Artifact }) {
  const runId = artifact.author.agentRunId
  // FR-612: the producing agent run, read by its id.
  const run = useRun(projectId, runId)
  if (runId && run.isPending) {
    return <LoadingState label="Loading what made this…" />
  }
  if (runId && run.isError) {
    return <ErrorState error={run.error} onRetry={() => void run.refetch()} title="What made this couldn't load" />
  }
  return <WhyRowsView rows={buildArtifactWhy(projectId, artifact, run.data)} />
}

/** FR-568 on a Build artefact view: the Why panel for the version shown (collapsed). */
export function BuildArtifactWhy({ projectId, artifact, label }: { projectId: string; artifact: Artifact; label: string }) {
  return (
    <WhyPanel label={label}>
      <Rows projectId={projectId} artifact={artifact} />
    </WhyPanel>
  )
}

function GatedRows({ projectId, type, version }: { projectId: string; type: ArtifactType; version: number }) {
  const artifact = useArtifactVersion(projectId, type, version)
  if (artifact.isPending) {
    return <LoadingState label="Loading what made this…" />
  }
  if (artifact.isError) {
    return <ErrorState error={artifact.error} onRetry={() => void artifact.refetch()} title="What made this couldn't load" />
  }
  return <Rows projectId={projectId} artifact={artifact.data} />
}

/** FR-568 on a Build gate card: the Why of the artefact version it decides on (an escalation has none recorded). */
export function BuildGateWhy({
  projectId,
  gate,
  label,
}: {
  projectId: string
  gate: { artifactType: ArtifactType | null; artifactVersion: number | null }
  label: string
}) {
  return (
    <WhyPanel label={label}>
      {gate.artifactType && gate.artifactVersion !== null ? (
        <GatedRows projectId={projectId} type={gate.artifactType} version={gate.artifactVersion} />
      ) : (
        <WhyRowsView rows={{}} />
      )}
    </WhyPanel>
  )
}
