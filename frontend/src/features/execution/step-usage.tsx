import type { ReactNode } from 'react'

import { formatNumber, formatPercent } from '../../lib/format'
import type { ExecutionStepSummary, RunUsage } from './execution-api'

const NOT_RECORDED = 'Not recorded'
const NOT_KNOWN = 'Not known'
const NOT_KNOWN_YET = 'Not known yet'

/** A term and its value in a wrapping line of facts. */
export function Fact({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="flex gap-1">
      <dt className="text-muted-foreground">{term}</dt>
      <dd className="tabular-nums">{children}</dd>
    </div>
  )
}

/** FR-638: the share of the input tokens read from the provider's cache. */
export function CachedShareFact({ usage, unknown = NOT_RECORDED }: { usage: RunUsage | undefined; unknown?: string }) {
  return <Fact term="Input from cache">{usage?.cachedShare == null ? unknown : formatPercent(usage.cachedShare)}</Fact>
}

/**
 * FR-638: the tokens, cached share and tool calls of all the step's agent runs. The API counts a run once it has ended and
 * sends zeros until then, so zeros all round mean "unknown" and never read as 0. A step that hasn't run has nothing to show.
 */
export function StepUsage({ step }: { step: Pick<ExecutionStepSummary, 'status' | 'attempt' | 'usage' | 'toolCallCount'> }) {
  const { usage, toolCallCount } = step
  const running = step.status === 'in_progress'
  const tokens = usage ? usage.inputTokens + usage.outputTokens : 0
  const counted = tokens > 0 || (toolCallCount ?? 0) > 0
  if (!counted && !running && step.attempt === 0) {
    return null
  }
  const unknown = running ? NOT_KNOWN_YET : NOT_RECORDED
  // A running step's numbers leave out the conversation that is still going on.
  const soFar = running && counted ? ' so far' : ''
  return (
    <dl aria-label="Usage" className="flex flex-wrap gap-x-6 gap-y-1 text-sm">
      <Fact term={`Tokens in / out${soFar}`}>
        {usage && tokens > 0 ? `${formatNumber(usage.inputTokens)} / ${formatNumber(usage.outputTokens)}` : unknown}
      </Fact>
      {/* The API sends no share when one of the runs didn't record its split. */}
      <CachedShareFact usage={usage} unknown={counted ? NOT_KNOWN : unknown} />
      <Fact term={`Tool calls${soFar}`}>{counted && toolCallCount !== undefined ? formatNumber(toolCallCount) : unknown}</Fact>
    </dl>
  )
}
