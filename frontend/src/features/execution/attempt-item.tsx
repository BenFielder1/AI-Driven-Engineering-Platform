import type { ReactNode } from 'react'

import { Badge } from '../../components/ui/badge'
import { formatDateTime, formatDuration, formatNumber } from '../../lib/format'
import { Link } from '../../lib/navigation'
import { stepAttemptOutcomeLabels } from '../projects/labels'
import { ToolCallsTable } from '../runs/tool-calls'
import { continuationsText, type StepAttempt, type StepAttemptRun } from './execution-api'
import { ViolationList } from './execution-steps'

const outcomeTones = { accepted: 'success', rejected: 'danger', error: 'danger' } as const

function Fact({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="flex gap-1">
      <dt className="text-muted-foreground">{term}</dt>
      <dd className="tabular-nums">{children}</dd>
    </div>
  )
}

/** One agent run of an attempt, with a link to its details. `of` completes the link's name for screen readers. */
function RunFacts({ projectId, run, of, children }: { projectId: string; run: StepAttemptRun; of: string; children?: ReactNode }) {
  return (
    <dl className="flex flex-wrap gap-x-5 gap-y-1 text-xs">
      <Fact term="Model">
        <code>{run.model}</code>
      </Fact>
      <Fact term="Tokens in / out">
        {formatNumber(run.inputTokens)} / {formatNumber(run.outputTokens)}
      </Fact>
      {children}
      <Fact term="Duration">{formatDuration(run.durationMs)}</Fact>
      <Fact term="Agent run">
        <Link to="/build/$projectId/runs" params={{ projectId }} search={{ run: run.id }} className="text-primary underline">
          Details{' '}<span className="sr-only">of the agent run for {of}</span>
        </Link>
      </Fact>
    </dl>
  )
}

/** FR-632: a continued attempt's conversations, oldest first; each links to its own agent run. */
function Conversations({ projectId, attempt, runs }: { projectId: string; attempt: number; runs: readonly StepAttemptRun[] }) {
  return (
    <ol aria-label={`Conversations of attempt ${String(attempt)}`} className="flex flex-col gap-2">
      {runs.map((run, i) => (
        <li key={run.id} className="flex flex-col gap-1 border-l-2 border-border pl-3">
          <span className="text-xs font-semibold">
            Conversation {i + 1}
            {i > 0 && <span className="font-normal text-muted-foreground"> (continues conversation {i})</span>}
          </span>
          <RunFacts projectId={projectId} run={run} of={`attempt ${String(attempt)}, conversation ${String(i + 1)}`}>
            {run.toolCallCount !== undefined && <Fact term="Tool calls used">{formatNumber(run.toolCallCount)}</Fact>}
          </RunFacts>
        </li>
      ))}
    </ol>
  )
}

/** FR-57, FR-631, FR-632: one attempt of a step: outcome, tool calls used, its conversations, findings and files. */
export function AttemptItem({ projectId, attempt }: { projectId: string; attempt: StepAttempt }) {
  const { run } = attempt
  const conversations = attempt.conversations ?? []
  const continuations = attempt.continuations ?? 0
  return (
    <li aria-label={`Attempt ${String(attempt.attempt)}`} className="flex flex-col gap-2 rounded-md border border-border/60 p-3 text-sm">
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-semibold">Attempt {attempt.attempt}</span>
        <Badge tone={outcomeTones[attempt.outcome]}>{stepAttemptOutcomeLabels[attempt.outcome]}</Badge>
        {continuations > 0 && <span className="text-xs">{continuationsText(continuations)}</span>}
        <time dateTime={attempt.createdAt} className="text-xs text-muted-foreground">
          {formatDateTime(attempt.createdAt)}
        </time>
      </div>
      {run && attempt.toolCallCount !== undefined && (
        <dl className="text-xs">
          <Fact term="Tool calls used">{formatNumber(attempt.toolCallCount)}</Fact>
        </dl>
      )}
      {conversations.length > 1 ? (
        <Conversations projectId={projectId} attempt={attempt.attempt} runs={conversations} />
      ) : run ? (
        <RunFacts projectId={projectId} run={run} of={`attempt ${String(attempt.attempt)}`} />
      ) : (
        <p className="text-xs text-muted-foreground">The agent run of this attempt is no longer recorded.</p>
      )}
      {attempt.violations.length > 0 && (
        <ViolationList title={`Guardian violations (${String(attempt.violations.length)})`} violations={attempt.violations} />
      )}
      {attempt.warnings.length > 0 && (
        <ViolationList title={`Guardian warnings (${String(attempt.warnings.length)})`} violations={attempt.warnings} />
      )}
      {attempt.producedFiles.length > 0 && (
        <p className="text-xs break-words">
          Committed: {attempt.producedFiles.map((f) => (f.deleted ? `${f.path} (deleted)` : f.path)).join(', ')}
        </p>
      )}
      <div className="flex flex-col gap-1">
        <span className="text-xs font-semibold">Tool calls ({attempt.toolCalls.length})</span>
        <ToolCallsTable calls={attempt.toolCalls} caption={`Repository tool calls of attempt ${String(attempt.attempt)}`} />
      </div>
    </li>
  )
}
