import type { ReactNode } from 'react'

import type { Schemas } from '../../api/client'
import { formatCost, formatNumber, formatPercent } from '../../lib/format'

/** FR-605, §4.134: an agent run's usage (input split into uncached, cached and written; cost null = unknown). */
export type RunUsageData = Schemas['AgentRunUsageDto']

/** FR-602: the words for a cost the catalog can't price. Never shown as $0.00. */
export const COST_UNKNOWN = 'Cost unknown'

/** FR-602, FR-605: a run's cost, or "Cost unknown" when its model has no price. */
export function usageCostText(cost: number | null): string {
  return cost === null ? COST_UNKNOWN : formatCost(cost)
}

/** FR-605: "76.9% of input from cache", or null when no input was sent or the split wasn't recorded (runs before 1.1.0). */
export function cachedShareText(share: number | null | undefined): string | null {
  return share == null ? null : `${formatPercent(share)} of input from cache`
}

/** FR-605: "400,000 cached · 100,000 written", or null when the split wasn't recorded. */
export function cacheSplitText(usage: Pick<RunUsageData, 'cachedInputTokens' | 'cacheWriteTokens'>): string | null {
  if (usage.cachedInputTokens === null && usage.cacheWriteTokens === null) {
    return null
  }
  return `${formatNumber(usage.cachedInputTokens ?? 0)} cached · ${formatNumber(usage.cacheWriteTokens ?? 0)} written`
}

/** FR-605: the usage as short facts for a timeline entry: the cache split, the cached share and the cost. */
export function usageFacts(usage: RunUsageData): string[] {
  return [cacheSplitText(usage), cachedShareText(usage.cachedShare), usageCostText(usage.cost)].filter(
    (fact): fact is string => fact !== null,
  )
}

const NOT_RECORDED = 'Not recorded'

/**
 * FR-605: the full usage as term/value rows, for a page that already renders a description list (its own row
 * style). Input tokens count every input token, as token budgets do; the three lines under it split them.
 */
export function usageRows(usage: RunUsageData): { term: string; value: ReactNode }[] {
  const recorded = (n: number | null) => (n === null ? NOT_RECORDED : formatNumber(n))
  // A run before 1.1.0 recorded no split: its uncached input is unknown too, not the whole input.
  const split = usage.cachedInputTokens !== null || usage.cacheWriteTokens !== null
  return [
    { term: 'Input tokens', value: formatNumber(usage.inputTokens) },
    { term: 'Uncached input', value: split ? formatNumber(usage.uncachedInputTokens) : NOT_RECORDED },
    { term: 'Read from cache', value: recorded(usage.cachedInputTokens) },
    { term: 'Written to cache', value: recorded(usage.cacheWriteTokens) },
    { term: 'Output tokens', value: formatNumber(usage.outputTokens) },
    { term: 'Total tokens', value: formatNumber(usage.inputTokens + usage.outputTokens) },
    { term: 'Cached share', value: usage.cachedShare == null ? NOT_RECORDED : formatPercent(usage.cachedShare) },
    { term: 'Cost', value: <span data-testid="run-usage-cost">{usageCostText(usage.cost)}</span> },
  ]
}

/**
 * FR-605: an agent run's token split and cost, in words (never colour alone).
 * - `compact` (list rows): "520,000 / 5,000" (every input token / output) with the cached share under it.
 * - `full` (detail): a description list of every count, the cached share and the cost ("Cost unknown" when the model
 *   has no price, FR-602).
 */
export function RunUsage({ usage, variant = 'full' }: { usage: RunUsageData; variant?: 'compact' | 'full' }) {
  if (variant === 'compact') {
    const share = cachedShareText(usage.cachedShare)
    return (
      <span className="tabular-nums" data-testid="run-usage">
        {formatNumber(usage.inputTokens)} / {formatNumber(usage.outputTokens)}
        {share && <span className="block text-xs text-muted-foreground">{share}</span>}
      </span>
    )
  }
  return (
    <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-[auto_1fr]" data-testid="run-usage">
      {usageRows(usage).map((row) => (
        <div key={row.term} className="contents">
          <dt className="text-muted-foreground">{row.term}</dt>
          <dd className="tabular-nums">{row.value}</dd>
        </div>
      ))}
    </dl>
  )
}

/**
 * FR-602, FR-605: a total over several agent runs whose `cost` leaves out the runs of unknown cost. With none unknown,
 * the cost; with some, "≥ $x" (or "Cost unknown" when nothing was priced) and a note naming how many, so an unknown
 * cost never reads as $0.
 */
export function totalCostText(cost: number, unknownRuns: number): { value: string; note: string | null } {
  if (unknownRuns <= 0) {
    return { value: formatCost(cost), note: null }
  }
  const note = `Includes ${formatNumber(unknownRuns)} ${unknownRuns === 1 ? 'run' : 'runs'} with unknown cost`
  return { value: cost > 0 ? `≥ ${formatCost(cost)}` : COST_UNKNOWN, note }
}
