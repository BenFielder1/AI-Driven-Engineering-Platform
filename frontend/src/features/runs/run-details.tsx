import { Link } from '../../lib/navigation'
import type { ReactNode } from 'react'

import { Alert } from '../../components/ui/alert'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { artifactTypeLabels, llmProviderLabels } from '../projects/labels'
import { usageRows } from '../../components/shared/run-usage'
import { formatDuration, formatNumber } from '../../lib/format'
import { checkpointLabel, useReleaseVersionNames } from '../versions/version-label'
import { legacyPresetLabel, specialistText } from '../stack/legacy-preset'
import { RunStatusBadge } from './run-badges'
import { describeRunError, formatPromptVersion, isUnfinished, runWarningText } from './run-format'
import {
  agentLabel,
  isArtifactType,
  stageLabel,
  useRun,
  type AgentRun,
  type AgentRunDetail,
} from './runs-api'
import { ToolCallsTable } from './tool-calls'
import { DateTime } from '../../components/shared/date-time'

function Row({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="grid gap-1 py-1.5 text-sm sm:grid-cols-3">
      <dt className="font-medium text-muted-foreground">{term}</dt>
      <dd className="break-words sm:col-span-2">{children}</dd>
    </div>
  )
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="mt-5">
      <h3 className="mb-2 text-base font-semibold">{title}</h3>
      {children}
    </section>
  )
}

/** The fields every run has (shown from the list row at once, then from the detail response). */
function RunFields({ projectId, run }: { projectId: string; run: AgentRun }) {
  const unfinished = isUnfinished(run)
  const versionName = useReleaseVersionNames(projectId)(run.releaseVersionId)
  return (
    <>
      <dl>
        <Row term="Status">
          <RunStatusBadge status={run.status} />
        </Row>
        <Row term="Agent">{agentLabel(run.agent)}</Row>
        {run.continuationOf && (
          // FR-632: the run that reached a limit; this one carried on from its edits.
          <Row term="Continues">
            <Link to="/build/$projectId/runs" params={{ projectId }} search={{ run: run.continuationOf }} className="text-primary underline">
              The earlier run that reached a limit
            </Link>
          </Row>
        )}
        {run.agentKey && <Row term="Specialist">{specialistText(run.agentKey, run.legacyAgentKey)}</Row>}
        <Row term="Phase">{stageLabel(run.stageId)}</Row>
        {run.checkpoint !== null ? (
          <Row term="Release version">{checkpointLabel(versionName, run.checkpoint)}</Row>
        ) : (
          versionName && <Row term="Release version">{versionName}</Row>
        )}
        {run.presetId && <Row term="Preset">{legacyPresetLabel(run.presetId, run.presetVersion)}</Row>}
        {run.stepId && (
          <Row term="Execution step">
            <code className="text-xs">{run.stepId}</code>
          </Row>
        )}
        <Row term="Provider">{llmProviderLabels[run.provider]}</Row>
        <Row term="Model">
          <code>{run.model}</code>
        </Row>
        <Row term="Prompt template">{`${agentLabel(run.agent)} ${formatPromptVersion(run.promptVersion)}`}</Row>
        <Row term="Credential">{run.credentialLabel ?? 'Not recorded'}</Row>
        <Row term="Attempts">{run.attempts}</Row>
        <Row term="Repository tool calls">{formatNumber(run.toolCallCount)}</Row>
        {!unfinished ? (
          // FR-605: the input split (uncached, cached, written), the cached share and the cost (FR-602: "Cost unknown").
          usageRows(run.usage).map((row) => (
            <Row key={row.term} term={row.term}>
              {row.value}
            </Row>
          ))
        ) : (
          <>
            <Row term="Input tokens">Not known yet</Row>
            <Row term="Output tokens">Not known yet</Row>
            <Row term="Total tokens">Not known yet</Row>
            <Row term="Estimated cost">Not known yet</Row>
          </>
        )}
        <Row term="Duration">{unfinished ? 'Running…' : formatDuration(run.durationMs)}</Row>
        <Row term="Started">
          <DateTime iso={run.createdAt} />
        </Row>
        <Row term="Completed">
          {run.completedAt ? <DateTime iso={run.completedAt} /> : 'Not yet'}
        </Row>
      </dl>

      <Section title="Input artifacts">
        {run.inputArtifacts.length === 0 ? (
          <p className="text-sm text-muted-foreground">This run used no artifacts as input.</p>
        ) : (
          <ul className="flex flex-col gap-1 text-sm">
            {run.inputArtifacts.map((a) => (
              <li key={`${a.key}-${String(a.version)}`}>
                {isArtifactType(a.key) ? (
                  <Link
                    to="/build/$projectId/artifacts/$type"
                    params={{ projectId, type: a.key }}
                    search={{ version: a.version }}
                    className="text-primary underline"
                  >
                    {artifactTypeLabels[a.key]} v{a.version}
                  </Link>
                ) : (
                  <span>
                    {a.key} v{a.version}
                  </span>
                )}
              </li>
            ))}
          </ul>
        )}
      </Section>

      {run.userFeedback && (
        <Section title="Feedback and answers given to the agent">
          <p className="whitespace-pre-wrap break-words rounded-md border border-border/60 bg-muted/60 p-3 text-sm">
            {run.userFeedback}
          </p>
        </Section>
      )}

      {run.error && <RunError error={run.error} attempts={run.attempts} retrying={isUnfinished(run)} />}
    </>
  )
}

/**
 * The stored error. While the run is still unfinished it is the last failed attempt and the worker is retrying, so it
 * is a neutral note rather than a failure (FR-25).
 */
function RunError({ error, attempts, retrying }: { error: string; attempts: number; retrying: boolean }) {
  const { title, message } = describeRunError(error)
  if (retrying) {
    return (
      <Section title="Last attempt">
        <Alert tone="info" title="Last attempt failed — retrying">
          {title && <p>{title}</p>}
          <p className="whitespace-pre-wrap break-words">{message}</p>
          <p className="mt-1 text-muted-foreground">
            {attempts} attempt{attempts === 1 ? '' : 's'} so far.
          </p>
        </Alert>
      </Section>
    )
  }
  return (
    <Section title="Error">
      <Alert tone="error" title={title ?? 'The run failed'}>
        <p className="whitespace-pre-wrap break-words">{message}</p>
        <p className="mt-1 text-muted-foreground">
          After {attempts} attempt{attempts === 1 ? '' : 's'}.
        </p>
      </Alert>
    </Section>
  )
}

/**
 * FR-70, FR-71: the run's recorded warnings and its repository tool log (from the detail response). FR-160, FR-162:
 * the output token limit its calls used and how many continuations the answer took (null before 0.4.0 or until it succeeds).
 */
function RunToolLog({ run }: { run: AgentRunDetail }) {
  return (
    <>
      {(run.maxOutputTokens !== null || run.continuations !== null) && (
        <dl className="mt-1" aria-label="Output limits">
          {run.maxOutputTokens !== null && <Row term="Max output tokens">{formatNumber(run.maxOutputTokens)}</Row>}
          {run.continuations !== null && <Row term="Continuations">{formatNumber(run.continuations)}</Row>}
        </dl>
      )}
      {run.warnings.length > 0 && (
        <Section title="Warnings">
          <Alert tone="warning">
            <ul className="list-disc pl-5">
              {run.warnings.map((w) => (
                <li key={w}>{runWarningText(w)}</li>
              ))}
            </ul>
          </Alert>
        </Section>
      )}
      <Section title={`Repository tool calls (${String(run.toolCalls.length)})`}>
        <ToolCallsTable calls={run.toolCalls} caption="Repository tool calls of this run" />
      </Section>
    </>
  )
}

function RunOutput({ projectId, runId, run }: { projectId: string; runId: string; run: AgentRun }) {
  const detail = useRun(projectId, runId)
  if (detail.isPending) {
    return <LoadingState label="Loading the run output…" />
  }
  if (detail.isError) {
    return <ErrorState error={detail.error} onRetry={() => void detail.refetch()} title="The run output couldn't load" />
  }
  const d = detail.data
  const status = run.status
  if (d.output === null) {
    return (
      <p className="text-sm text-muted-foreground">
        {status === 'running' || status === 'queued'
          ? 'Running… The output appears here when the run finishes (agent output isn’t streamed).'
          : 'This run produced no output.'}
      </p>
    )
  }
  return (
    <>
      {d.outputTruncated && (
        <Alert tone="info" className="mb-2">
          The output is truncated: only the first 200,000 characters are shown.
        </Alert>
      )}
      <pre
        tabIndex={0}
        aria-label="Run output"
        className="max-h-[60vh] overflow-auto whitespace-pre-wrap break-words rounded-md border border-border/60 bg-muted/60 p-3 text-xs"
      >
        {d.output}
      </pre>
    </>
  )
}

/**
 * FR-23: every field of one agent run, its input artifact versions (linked), error and output. `summary` is the list
 * row (shown immediately); the detail request adds the output, or stands in when the run isn't on the current page.
 */
export function RunDetails({ projectId, runId, summary }: { projectId: string; runId: string; summary: AgentRun | undefined }) {
  const detail = useRun(projectId, runId)
  const run = detail.data?.run ?? summary
  if (!run) {
    if (detail.isError) {
      return <ErrorState error={detail.error} onRetry={() => void detail.refetch()} title="The run couldn't load" />
    }
    return <LoadingState label="Loading the run…" />
  }
  return (
    <>
      <RunFields projectId={projectId} run={run} />
      {detail.data && <RunToolLog run={detail.data} />}
      <Section title="Output">
        <RunOutput projectId={projectId} runId={runId} run={run} />
      </Section>
    </>
  )
}
