import type { Schemas } from '../../api/client'

type Usage = Schemas['AgentRunUsageDto']

/**
 * FR-605, §4.134: a mock agent run's usage. The input splits 60% read from the cache, 10% written to it and the rest
 * uncached (the backend's `uncached + cached + written = input`). `cost: null` is a model with no price (FR-602).
 */
export function mockUsage(inputTokens: number, outputTokens: number, cost: number | null): Usage {
  const cachedInputTokens = Math.floor(inputTokens * 0.6)
  const cacheWriteTokens = Math.floor(inputTokens * 0.1)
  return {
    inputTokens,
    uncachedInputTokens: inputTokens - cachedInputTokens - cacheWriteTokens,
    cachedInputTokens,
    cacheWriteTokens,
    outputTokens,
    cost,
    cachedShare: inputTokens > 0 ? Math.round((cachedInputTokens / inputTokens) * 1e4) / 1e4 : null,
  }
}

/** §4.134's worked example: claude-sonnet-5-5, 20,000 uncached, 400,000 cached, 100,000 written, 5,000 out → 0.38. */
export const workedExampleUsage: Usage = {
  inputTokens: 520_000,
  uncachedInputTokens: 20_000,
  cachedInputTokens: 400_000,
  cacheWriteTokens: 100_000,
  outputTokens: 5_000,
  cost: 0.38,
  cachedShare: 0.7692,
}

/** FR-605: a run's totals over its agent runs' usage, as `PipelineRunDto` carries them (cost leaves unknown runs out). */
export function usageTotals(usages: readonly (Usage | null | undefined)[]): {
  cachedInputTokens: number
  cacheWriteTokens: number
  cachedShare: number | null
  costUnknownRuns: number
} {
  const known = usages.filter((u): u is Usage => u != null)
  const input = known.reduce((n, u) => n + u.inputTokens, 0)
  const cachedInputTokens = known.reduce((n, u) => n + (u.cachedInputTokens ?? 0), 0)
  return {
    cachedInputTokens,
    cacheWriteTokens: known.reduce((n, u) => n + (u.cacheWriteTokens ?? 0), 0),
    cachedShare: input > 0 ? Math.round((cachedInputTokens / input) * 1e4) / 1e4 : null,
    costUnknownRuns: known.filter((u) => u.cost === null).length,
  }
}
