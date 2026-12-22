// FR-639: what a benchmark run used, from the API's answers, and the comparison with SPEC §1's two targets. Pure.
// A number the instance doesn't report is NOT_REPORTED, in the JSON too. It is never 0, and a sum with one in it isn't a number.

export const NOT_REPORTED = 'not reported'
export const TOKEN_REDUCTION_TARGET = 0.6
export const STEPS_WITHOUT_LIMIT_FAILURE_TARGET = 0.9
/** 1.0.0's fixed limit (RepoToolLimits.MaxCallsPerRun). */
export const TOOL_CALLS_1_0_0 = 25

const known = (value) => typeof value === 'number' && Number.isFinite(value)

export function sum(values) {
  let total = 0
  for (const value of values) {
    if (!known(value)) return NOT_REPORTED
    total += value
  }
  return total
}

export const mean = (values) => {
  const total = sum(values)
  return values.length === 0 || !known(total) ? NOT_REPORTED : total / values.length
}

/**
 * One agent run's usage: `usage` (1.1.0, FR-605) when the answer has it, else 1.0.0's totals.
 * 1.0.0 has no cache counts. Its Anthropic requests ask for no caching, and Anthropic caches only on request, so there every input
 * token is uncached. Other providers cache by themselves, so their split in 1.0.0 is unknown.
 */
export function usageOf(run) {
  // A run that is still going has numbers that aren't final.
  if (run.status === 'running') return { input: NOT_REPORTED, output: NOT_REPORTED, cached: NOT_REPORTED, cacheWrites: NOT_REPORTED, uncached: NOT_REPORTED, cost: NOT_REPORTED }
  const { inputTokens: input, outputTokens: output } = run.usage ?? run
  const nothing = input === 0 && output === 0
  const orNothing = (value) => value ?? (nothing ? 0 : NOT_REPORTED)
  if (run.usage) {
    const { cachedInputTokens: cached, cacheWriteTokens: written, uncachedInputTokens: uncached, cost } = run.usage
    // Without cache counts the API's uncached number is just the whole input.
    return { input, output, cached: orNothing(cached), cacheWrites: orNothing(written), uncached: orNothing(cached == null || written == null ? null : uncached), cost: orNothing(cost) }
  }
  return {
    input,
    output,
    cached: orNothing(null),
    cacheWrites: orNothing(null),
    uncached: run.provider === 'anthropic' ? input : orNothing(null),
    cost: orNothing(run.costEstimate > 0 ? run.costEstimate : null), // 1.0.0 stores 0 for a model without a price
  }
}

export function sumUsage(runs) {
  const each = runs.map(usageOf)
  return Object.fromEntries(['input', 'uncached', 'cached', 'cacheWrites', 'output', 'cost'].map((name) => [name, sum(each.map((u) => u[name]))]))
}

/** How often an attempt reached a limit. */
export function limitHits(attempt, maxToolCalls) {
  const continuations = attempt.continuations ?? 0
  const refused = (attempt.toolCalls ?? []).some((c) => c.error === 'TOOL_LIMIT')
  const last = attempt.conversations?.at(-1)
  // Every continuation follows a limit. After one, a refused call can't be tied to a conversation, so the last one's count decides.
  const lastHit = continuations === 0 ? refused : last !== undefined && last.toolCallCount >= maxToolCalls
  return continuations + (lastHit ? 1 : 0)
}

/** Attempts by outcome, and rejections by cause: each code once for each rejected attempt. */
export function countAttempts(attempts) {
  const causes = {}
  for (const attempt of attempts.filter((a) => a.outcome === 'rejected')) {
    const codes = [...new Set((attempt.violations ?? []).filter((v) => v.severity !== 'warning').map((v) => v.code))]
    for (const code of codes.length ? codes : ['NO_CODE']) causes[code] = (causes[code] ?? 0) + 1
  }
  const count = (outcome) => attempts.filter((a) => a.outcome === outcome).length
  return { attempts: attempts.length, rejected: count('rejected'), errors: count('error'), causes }
}

/** The most runs that were going on at one moment. */
export function mostAtOnce(runs) {
  const events = runs.filter((r) => r.completedAt).flatMap((r) => [[Date.parse(r.createdAt), 1], [Date.parse(r.completedAt), -1]])
  let [now, most] = [0, 0]
  for (const [, change] of events.sort((a, b) => a[0] - b[0] || a[1] - b[1])) most = Math.max(most, (now += change))
  return most
}

/**
 * The measurement of one project.
 * @param {{ steps: any[], attempts: Record<string, any[]>, runs: any[], maxToolCalls: number, reportsContinuations: boolean, provider: string, model: string }} data
 * `attempts` by step id; `runs` are all the project's agent runs.
 */
export function measure({ steps, attempts, runs, maxToolCalls, reportsContinuations, provider, model }) {
  const ids = new Set(steps.map((s) => s.id))
  const stepRuns = runs.filter((r) => r.agent === 'code_generator' && ids.has(r.stepId))
  const others = runs.filter((r) => !stepRuns.includes(r) && r.provider === provider)
  const perStep = steps.map((step) => {
    const own = attempts[step.id] ?? []
    const hits = own.map((a) => limitHits(a, maxToolCalls))
    const mine = stepRuns.filter((r) => r.stepId === step.id)
    return {
      number: step.number,
      title: step.title,
      status: step.status,
      ...sumUsage(mine),
      toolCalls: sum(mine.map((r) => r.toolCallCount)),
      limitHits: hits.reduce((a, b) => a + b, 0),
      continuations: reportsContinuations ? sum(own.map((a) => a.continuations)) : NOT_REPORTED,
      failedAttemptsAtLimit: own.filter((a, i) => a.outcome !== 'accepted' && hits[i] > 0).length,
      ...countAttempts(own),
    }
  })
  const times = (rows, name) => rows.map((r) => r[name]).filter(Boolean).map((t) => Date.parse(t))
  const start = Math.min(...times(stepRuns, 'createdAt'))
  const end = Math.max(...times(steps, 'completedAt'), ...times(stepRuns, 'completedAt'))
  return {
    totals: {
      ...sumUsage(stepRuns),
      wallSeconds: Number.isFinite(end - start) ? Math.round((end - start) / 1000) : NOT_REPORTED,
      toolCalls: sum(perStep.map((s) => s.toolCalls)),
      limitHits: sum(perStep.map((s) => s.limitHits)),
      continuations: sum(perStep.map((s) => s.continuations)),
      ...countAttempts(steps.flatMap((s) => attempts[s.id] ?? [])),
      failedAgentRuns: stepRuns.filter((r) => r.status === 'failed').length,
      mostRunsAtOnce: mostAtOnce(stepRuns),
    },
    steps: perStep,
    otherModels: [...new Set(stepRuns.map((r) => `${r.provider}/${r.model}`))].filter((m) => m !== `${provider}/${model}`),
    outsideExecution: { runs: others.length, ...sumUsage(others) },
  }
}

// ---- The table ------------------------------------------------------------------------------------------------------

const whole = (value) => (known(value) ? Math.round(value).toLocaleString('en-US') : NOT_REPORTED)
const oneDecimal = (value) => (known(value) ? String(Math.round(value * 10) / 10) : NOT_REPORTED)
const money = (value) => (known(value) ? value.toFixed(2) : NOT_REPORTED)
const time = (seconds) => (known(seconds) ? `${Math.floor(Math.round(seconds / 60) / 60)}h ${String(Math.round(seconds / 60) % 60).padStart(2, '0')}m` : NOT_REPORTED)

export const TABLE_HEAD = [
  '| Run | Repeats | Uncached input | Cached input | Cache writes | Output | Cost (USD) | Time | Tool calls | Limit hits | Continuations | Attempts | Rejections by cause |',
  '| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |',
].join('\n')

/** One row for the results of one label: the mean of the repeats. */
export function tableRow(results) {
  const of = (name) => mean(results.map((r) => r.totals[name]))
  const causes = {}
  for (const { totals } of results) for (const [code, n] of Object.entries(totals.causes)) causes[code] = (causes[code] ?? 0) + n
  const rejected = of('rejected')
  const listed = Object.entries(causes).sort().map(([code, n]) => `${code} ${oneDecimal(n / results.length)}`).join(', ')
  const errors = of('errors')
  const cells = [
    results[0].label + (results.every((r) => r.status === 'completed') ? '' : ` (${results.map((r) => r.status).join(', ')})`),
    results.length,
    whole(of('uncached')), whole(of('cached')), whole(of('cacheWrites')), whole(of('output')), money(of('cost')), time(of('wallSeconds')),
    oneDecimal(of('toolCalls')), oneDecimal(of('limitHits')), oneDecimal(of('continuations')), oneDecimal(of('attempts')),
    `${oneDecimal(rejected)}${listed ? ` (${listed})` : ''}${errors ? `; errors ${oneDecimal(errors)}` : ''}`,
  ]
  return `| ${cells.join(' | ')} |`
}

// ---- The targets ----------------------------------------------------------------------------------------------------

const verdict = (met) => (met ? 'met' : 'missed')
const percent = (share) => `${(share * 100).toFixed(1)}%`

/**
 * Target 1: uncached input at least 60% below 1.0.0, tokens written to the cache included (D-1.1.0-58). Only completed runs can be compared.
 */
export function checkTokens(base, other, { withWrites = true } = {}) {
  const inputs = (results) => mean(results.map((r) => (withWrites ? sum([r.totals.uncached, r.totals.cacheWrites]) : r.totals.uncached)))
  const before = mean(base.map((r) => r.totals.uncached)) // 1.0.0 never asks for a cache, so it writes none
  const after = inputs(other)
  if (!known(before) || !known(after) || before === 0) {
    const missing = base.length === 0 || other.length === 0 ? 'there is no completed run of both' : 'uncached input isn\'t reported for both'
    return { result: 'cannot be checked', detail: missing }
  }
  const lower = 1 - after / before
  return { result: verdict(lower >= TOKEN_REDUCTION_TARGET), value: lower, detail: `${percent(lower)} lower (${whole(before)} to ${whole(after)})` }
}

/**
 * Target 2: at least 90% of steps finish without a failed attempt caused by the tool limit. The API doesn't say why an attempt failed, so a
 * failed attempt that reached a limit counts as caused by it. A run stopped by a blocked step counts, with its unfinished steps against it.
 */
export function checkSteps(results) {
  const steps = results.filter((r) => r.status === 'completed' || r.status === 'blocked').flatMap((r) => r.steps)
  if (steps.length === 0) return { result: 'cannot be checked', detail: 'no run came to an end' }
  const good = steps.filter((s) => s.status === 'completed' && s.failedAttemptsAtLimit === 0).length
  return { result: verdict(good / steps.length >= STEPS_WITHOUT_LIMIT_FAILURE_TARGET), value: good / steps.length, detail: `${good} of ${steps.length} steps (${percent(good / steps.length)})` }
}

/** What makes results not comparable; empty when they are. */
export function mismatches(results) {
  const differ = (name, of) => (new Set(results.map(of)).size > 1 ? [`${name} differs: ${[...new Set(results.map(of))].join(', ')}`] : [])
  return [
    ...differ('the provider', (r) => r.provider),
    ...differ('the model', (r) => r.model),
    ...differ('the benchmark input', (r) => r.inputHash),
    ...results.filter((r) => r.otherModels.length).map((r) => `${r.label} (${r.projectId}) also used ${r.otherModels.join(', ')}`),
    ...results.filter((r) => r.provider === 'fake').map((r) => `${r.label} (${r.projectId}) is a rehearsal on the Fake provider, not a measurement`),
  ]
}

/** The table and the target checks as Markdown for PROGRESS.md. */
export function report(results) {
  const labels = [...new Set(results.map((r) => r.label))].sort()
  const of = (label) => results.filter((r) => r.label === label)
  const done = (label) => of(label).filter((r) => r.status === 'completed')
  const lines = [`FR-639 benchmark: ${results[0].provider} ${results[0].model}, 12 steps, means of completed runs.`, '', TABLE_HEAD]
  for (const label of labels) if (done(label).length) lines.push(tableRow(done(label)))
  const unfinished = results.filter((r) => r.status !== 'completed')
  for (const r of unfinished) lines.push(tableRow([r]))
  if (unfinished.length) lines.push('', `Not in the means: ${unfinished.length} run(s) that didn't complete, each in its own row.`)
  lines.push('')
  const measured = labels.filter((l) => l !== '1.0.0')
  for (const label of measured) {
    const [tokens, withoutWrites, steps] = [checkTokens(done('1.0.0'), done(label)), checkTokens(done('1.0.0'), done(label), { withWrites: false }), checkSteps(of(label))]
    lines.push(
      `- ${label}: uncached input, cache writes included, at least 60% lower than 1.0.0: **${tokens.result}**, ${tokens.detail}. Without cache writes: ${withoutWrites.detail}.`,
      `- ${label}: at least 90% of steps without a failed attempt at the tool limit: **${steps.result}**, ${steps.detail}.`,
    )
  }
  if (measured.length === 0) lines.push('- No 1.1.0 result, so the targets aren\'t checked.')
  return lines.join('\n')
}
