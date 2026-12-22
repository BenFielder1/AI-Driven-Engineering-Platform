// FR-639: node --test scripts/perf/build-benchmark/build-benchmark.test.mjs
// No network: the runs go against a pretend instance that answers as 1.0.0 or 1.1.0 does.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { createApi } from './lib/api.mjs'
import { chooseProvider, createStop, runBenchmark } from './lib/benchmark.mjs'
import { checkSteps, checkTokens, countAttempts, limitHits, mean, measure, mismatches, mostAtOnce, NOT_REPORTED, report, sum, sumUsage, tableRow, usageOf } from './lib/measure.mjs'
import { canonicalStep, headingsOf, loadInput, planDocument, planProblems, readPlanDocument, REQUIRED_SECTIONS, requirementsOf, rounds, samePlan, withoutNewFields } from './lib/plan.mjs'
import { readOptions } from './run.mjs'

const input = loadInput()
const { steps, specification } = input
const copy = () => structuredClone(steps)

// ---- The input ------------------------------------------------------------------------------------------------------

test('FR639 the plan has 12 steps and follows the plan rules of both versions', () => {
  assert.equal(steps.length, 12)
  assert.deepEqual(planProblems(steps, { specification }), [])
  assert.deepEqual(planProblems(withoutNewFields(steps), { specification }), [])
  assert.ok(steps.every((s) => s.sections.length > 0 && Array.isArray(s.read) && Array.isArray(s.shared)))
})

test('FR639 the specification has the required sections, is long, and every requirement is covered', () => {
  const headings = headingsOf(specification)
  for (const section of REQUIRED_SECTIONS) assert.ok(headings.includes(section.toLowerCase()), section)
  assert.equal(new Set(headings).size, headings.length, 'a repeated heading would be ambiguous')
  assert.ok(specification.length > 30_000)
  const requirements = requirementsOf(specification)
  assert.equal(requirements.length, 16)
  assert.deepEqual(requirements.filter((id) => !steps.some((s) => s.covers.includes(id))), [])
})

test('FR639 the plan has steps that can run together, shared files, later changes and one large step', () => {
  assert.deepEqual(rounds(steps, 1).length, 12)
  const three = rounds(steps, 3)
  assert.deepEqual(three, [[1], [2, 3, 4], [5, 7], [6, 9], [8], [10], [11], [12]])
  const changes = steps.filter((s) => s.files.some((f) => f.action === 'modify'))
  assert.ok(changes.length >= 6)
  assert.ok(steps.filter((s) => s.files.some((f) => f.path === 'server/src/app.ts')).length >= 4)
  assert.ok(Math.max(...steps.map((s) => s.files.length)) >= 15)
})

test('FR639 a saved plan document reads back to the same steps', () => {
  assert.ok(samePlan(readPlanDocument(planDocument(steps)), steps))
  assert.ok(!samePlan(withoutNewFields(steps), steps))
  assert.deepEqual(Object.keys(canonicalStep(withoutNewFields(steps)[0])).includes('sections'), false)
  assert.throws(() => readPlanDocument('no plan'), /0 plan blocks/)
})

test('FR639 the plan rules name what is wrong', () => {
  const broken = (change) => {
    const plan = copy()
    change(plan)
    return planProblems(plan, { specification }).join('\n')
  }
  assert.match(broken((p) => p[4].dependencies.push(5)), /Step 5 depends on step 5/)
  assert.match(broken((p) => (p[5].dependencies = [2])), /Step 6 modifies 'server\/src\/routes\/auth.ts' but doesn't depend on step 5/)
  assert.match(broken((p) => (p[5].dependencies = [2])), /Steps 5 and 6 both change 'server\/src\/routes\/auth.ts'/)
  assert.match(broken((p) => p[1].read.push('web/src/api.ts')), /Step 2 reads 'web\/src\/api.ts' but doesn't depend on step 4/)
  assert.match(broken((p) => p[2].sections.push('Prices')), /names the section 'Prices'/)
  assert.match(broken((p) => (p[2].covers = [])), /Step 3 covers nothing/)
  assert.match(broken((p) => p[2].files.push({ path: 'package-lock.json', action: 'create' })), /protected path/)
  assert.match(broken((p) => p[2].files.push({ path: '../x.ts', action: 'create' })), /unsafe path/)
  assert.match(broken((p) => p[2].files.push({ path: 'server/src/db.ts', action: 'create' })), /which step 2 creates/)
})

// ---- The numbers ----------------------------------------------------------------------------------------------------

const newRun = (over = {}, usage = {}) => ({
  provider: 'anthropic', inputTokens: 100, outputTokens: 10, costEstimate: 0, toolCallCount: 1,
  usage: { inputTokens: 100, uncachedInputTokens: 20, cachedInputTokens: 70, cacheWriteTokens: 10, outputTokens: 10, cost: 0.5, ...usage }, ...over,
})
const oldRun = (over = {}) => ({ provider: 'anthropic', inputTokens: 100, outputTokens: 10, costEstimate: 0.25, toolCallCount: 1, ...over })

test('FR639 a missing number makes a sum not reported, never 0', () => {
  assert.equal(sum([1, 2]), 3)
  assert.equal(sum([]), 0)
  assert.equal(sum([1, NOT_REPORTED]), NOT_REPORTED)
  assert.equal(sum([1, null]), NOT_REPORTED)
  assert.equal(mean([]), NOT_REPORTED)
  assert.equal(mean([1, 3]), 2)
})

test('FR639 usage of 1.1.0 and of 1.0.0', () => {
  assert.deepEqual(usageOf(newRun()), { input: 100, output: 10, cached: 70, cacheWrites: 10, uncached: 20, cost: 0.5 })
  assert.deepEqual(usageOf(oldRun()), { input: 100, output: 10, cached: NOT_REPORTED, cacheWrites: NOT_REPORTED, uncached: 100, cost: 0.25 })
  const openai = usageOf(oldRun({ provider: 'openai', costEstimate: 0 }))
  assert.equal(openai.uncached, NOT_REPORTED)
  assert.equal(openai.cost, NOT_REPORTED)
})

test('FR639 a run without cache counts or a price is not reported, and a run that never got an answer is 0', () => {
  const split = usageOf(newRun({}, { uncachedInputTokens: 100, cachedInputTokens: null, cacheWriteTokens: null, cost: null }))
  assert.deepEqual([split.uncached, split.cached, split.cost], [NOT_REPORTED, NOT_REPORTED, NOT_REPORTED])
  const empty = newRun({}, { inputTokens: 0, outputTokens: 0, uncachedInputTokens: 0, cachedInputTokens: null, cacheWriteTokens: null, cost: null })
  assert.equal(usageOf(newRun({ status: 'running' })).input, NOT_REPORTED)
  assert.deepEqual(sumUsage([newRun(), empty]), { input: 100, uncached: 20, cached: 70, cacheWrites: 10, output: 10, cost: 0.5 })
})

test('FR639 limit hits: a refused call in 1.0.0; continuations and a full last conversation in 1.1.0', () => {
  assert.equal(limitHits({ toolCalls: [{ error: null }, { error: 'NOT_FOUND' }] }, 25), 0)
  assert.equal(limitHits({ toolCalls: [{ error: null }, { error: 'TOOL_LIMIT' }] }, 25), 1)
  assert.equal(limitHits({ continuations: 1, toolCalls: [{ error: 'TOOL_LIMIT' }], conversations: [{ toolCallCount: 80 }, { toolCallCount: 15 }] }, 80), 1)
  assert.equal(limitHits({ continuations: 2, toolCalls: [], conversations: [{ toolCallCount: 80 }, { toolCallCount: 80 }, { toolCallCount: 80 }] }, 80), 3)
})

test('FR639 rejections count each cause once an attempt, and errors apart', () => {
  const v = (code, severity = 'error') => ({ code, severity })
  assert.deepEqual(
    countAttempts([
      { outcome: 'rejected', violations: [v('PLAN_ALIGNMENT'), v('PLAN_ALIGNMENT'), v('SECRET_DETECTED'), v('FILE_LIMIT', 'warning')] },
      { outcome: 'rejected', violations: [v('PLAN_ALIGNMENT')] },
      { outcome: 'error', violations: [] },
      { outcome: 'accepted', violations: [] },
    ]),
    { attempts: 4, rejected: 2, errors: 1, causes: { PLAN_ALIGNMENT: 2, SECRET_DETECTED: 1 } },
  )
})

test('FR639 the most runs at one moment', () => {
  const run = (a, b) => ({ createdAt: `2026-01-01T00:0${a}:00Z`, completedAt: `2026-01-01T00:0${b}:00Z` })
  assert.equal(mostAtOnce([run(0, 1), run(1, 2)]), 1)
  assert.equal(mostAtOnce([run(0, 3), run(1, 2), run(2, 4)]), 2)
})

test('FR639 only the code generator\'s runs of the plan\'s steps are measured', () => {
  const at = { createdAt: '2026-01-01T10:00:00Z', completedAt: '2026-01-01T10:30:00Z', status: 'succeeded', model: 'm' }
  const result = measure({
    steps: [{ id: 'a', number: 1, title: 'A', status: 'completed', completedAt: '2026-01-01T10:31:00Z' }],
    attempts: { a: [{ outcome: 'accepted', violations: [], toolCalls: [], continuations: 0, conversations: [{ toolCallCount: 4 }] }] },
    runs: [
      newRun({ ...at, agent: 'code_generator', stepId: 'a', toolCallCount: 4 }),
      newRun({ ...at, agent: 'code_review', stepId: null }),
      newRun({ ...at, agent: 'plan_generator', stepId: null, provider: 'fake' }),
    ],
    maxToolCalls: 80, reportsContinuations: true, provider: 'anthropic', model: 'm',
  })
  assert.equal(result.totals.input, 100)
  assert.equal(result.totals.toolCalls, 4)
  assert.equal(result.totals.wallSeconds, 31 * 60)
  assert.deepEqual([result.outsideExecution.runs, result.outsideExecution.input], [1, 100])
  assert.deepEqual(result.otherModels, [])
})

// ---- The targets ----------------------------------------------------------------------------------------------------

const result = (label, uncached, over = {}) => ({
  label, status: 'completed', provider: 'anthropic', model: 'm', inputHash: 'h', projectId: 'p', otherModels: [],
  totals: { uncached, cached: NOT_REPORTED, cacheWrites: 0, output: 5, cost: 1.234, wallSeconds: 3_720, toolCalls: 7, limitHits: 0, continuations: NOT_REPORTED, attempts: 12, rejected: 1, errors: 0, causes: { FILE_LIMIT: 1 } },
  steps: Array.from({ length: 12 }, (_, i) => ({ number: i + 1, status: 'completed', failedAttemptsAtLimit: 0 })),
  ...over,
})

test('FR639 target 1: at least 60% lower, and no guess when a number is missing', () => {
  const base = [result('1.0.0', 900), result('1.0.0', 1_100)]
  assert.equal(checkTokens(base, [result('1.1.0-n1', 400)]).result, 'met')
  assert.equal(checkTokens(base, [result('1.1.0-n1', 401)]).result, 'missed')
  assert.equal(checkTokens([result('1.0.0', NOT_REPORTED)], [result('1.1.0-n1', 1)]).result, 'cannot be checked')
  assert.equal(checkTokens([], [result('1.1.0-n1', 1)]).result, 'cannot be checked')
})

test('FR639 target 1 counts cache writes as uncached (D-1.1.0-58), and never guesses them', () => {
  const base = [result('1.0.0', 1_000)]
  const withWrites = (cacheWrites) => [result('1.1.0-n1', 300, { totals: { ...result('', 300).totals, cacheWrites } })]
  assert.equal(checkTokens(base, withWrites(100)).result, 'met')
  assert.equal(checkTokens(base, withWrites(101)).result, 'missed')
  assert.equal(checkTokens(base, withWrites(101), { withWrites: false }).result, 'met')
  assert.equal(checkTokens(base, withWrites(NOT_REPORTED)).result, 'cannot be checked')
  assert.match(report([...base, ...withWrites(200)]), /\*\*missed\*\*, 50\.0% lower \(1,000 to 500\)\. Without cache writes: 70\.0% lower/)
})

test('FR639 target 2: 11 of 12 steps is met, 10 is missed, and a blocked run counts', () => {
  const withBad = (n) => result('1.1.0-n1', 1, { steps: result('', 1).steps.map((s, i) => ({ ...s, failedAttemptsAtLimit: i < n ? 1 : 0 })) })
  assert.equal(checkSteps([withBad(1)]).result, 'met')
  assert.equal(checkSteps([withBad(2)]).result, 'missed')
  const blocked = result('1.1.0-n1', 1, { status: 'blocked', steps: result('', 1).steps.map((s, i) => ({ ...s, status: i < 7 ? 'completed' : 'pending' })) })
  assert.equal(checkSteps([blocked]).result, 'missed')
  assert.equal(checkSteps([{ ...blocked, status: 'stopped' }]).result, 'cannot be checked')
})

test('FR639 the table says not reported, and keeps an unfinished run out of the means', () => {
  assert.equal(tableRow([result('1.0.0', 1_234_567)]), '| 1.0.0 | 1 | 1,234,567 | not reported | 0 | 5 | 1.23 | 1h 02m | 7 | 0 | not reported | 12 | 1 (FILE_LIMIT 1) |')
  const text = report([result('1.0.0', 1_000), result('1.1.0-n1', 300), result('1.1.0-n1', 9_000, { status: 'stopped' })])
  assert.match(text, /\| 1\.1\.0-n1 \| 1 \| 300 \|/)
  assert.match(text, /\| 1\.1\.0-n1 \(stopped\) \| 1 \| 9,000 \|/)
  assert.match(text, /1\.1\.0-n1: uncached input, cache writes included, at least 60% lower than 1\.0\.0: \*\*met\*\*, 70\.0% lower/)
})

test('FR639 results of different models, inputs or providers are not compared', () => {
  assert.deepEqual(mismatches([result('1.0.0', 1), result('1.1.0-n1', 1)]), [])
  assert.match(mismatches([result('1.0.0', 1), result('1.1.0-n1', 1, { model: 'x' })])[0], /the model differs/)
  assert.match(mismatches([result('1.0.0', 1, { otherModels: ['anthropic/y'] })])[0], /also used/)
  assert.match(mismatches([result('1.0.0', 1, { provider: 'fake' })])[0], /rehearsal/)
})

// ---- The command ----------------------------------------------------------------------------------------------------

const ARGS = ['--label', '1.1.0-n3', '--provider', 'anthropic', '--model', 'm']

test('FR639 it does not start without a confirmation that names the provider', () => {
  assert.throws(() => readOptions(ARGS), /costs money on anthropic/)
  assert.throws(() => readOptions([...ARGS, '--yes-this-costs-money-on', 'openai']), /costs money on anthropic/)
  const options = readOptions([...ARGS, '--yes-this-costs-money-on', 'anthropic', '--token-budget', '5000'])
  assert.equal(options.tokenBudget, 5_000)
  assert.throws(() => readOptions([...ARGS, '--parallel', '1', '--yes-this-costs-money-on', 'anthropic']), /doesn't agree/)
  assert.equal(readOptions([...ARGS, '--collect', 'id']).collect, 'id')
})

test('FR639 the provider\'s connection is chosen by id, and an unclear choice is refused', () => {
  const provider = (over) => [{ provider: 'anthropic', usable: true, reason: 'own_connection', connections: [{ id: 'c1', label: 'A' }], ...over }]
  assert.deepEqual(chooseProvider(provider(), 'anthropic'), { provider: 'anthropic', credentialId: 'c1' })
  assert.deepEqual(chooseProvider(provider({ reason: 'system_key', connections: [] }), 'anthropic'), { provider: 'anthropic' })
  assert.throws(() => chooseProvider(provider({ connections: [{ id: 'c1' }, { id: 'c2' }] }), 'anthropic'), /--connection/)
  assert.throws(() => chooseProvider(provider({ usable: false }), 'anthropic'), /Connect anthropic/)
  assert.throws(() => chooseProvider(provider(), 'openai'), /no provider/)
})

test('FR639 a GET survives a short outage; a POST and a refusal are not repeated', async () => {
  let calls = 0
  const answers = (...list) => async () => {
    const next = list[Math.min(calls++, list.length - 1)]
    if (next instanceof Error) throw next
    return new Response(JSON.stringify(next.body ?? {}), { status: next.status })
  }
  const api = (fetch) => ((calls = 0), createApi({ baseUrl: 'http://x', token: 't', fetch, sleep: async () => {} }))
  assert.deepEqual(await api(answers(new Error('down'), { status: 502 }, { status: 200, body: { a: 1 } }))('GET', '/a'), { a: 1 })
  assert.equal(calls, 3)
  await assert.rejects(api(answers({ status: 502 }))('POST', '/a', {}), /502/)
  assert.equal(calls, 1)
  await assert.rejects(api(answers({ status: 409, body: { errorCode: 'CONFLICT', details: ['why'] } }))('GET', '/a'), /409 CONFLICT.*why/)
  assert.equal(calls, 1)
})

// ---- A whole run against a pretend instance --------------------------------------------------------------------------

function pretendInstance({ newer, takesParallel = true, blockAt = -1, onPoll = () => {} }) {
  const phases = ['refinement', 'specification', 'planning', 'execution', 'review']
  const drafted = { specification: 'technical_specification', planning: 'implementation_plan' }
  const project = { id: 'p1', phase: 'refinement', tokensUsed: 0, paused: false, started: false, plan: [], done: 0, artifacts: {}, llm: {}, ...(newer ? { maxStepToolCalls: 80 } : {}) }
  const calls = []
  const state = () => ({
    phase: project.phase,
    artifacts: Object.keys(project.artifacts).map((type) => ({ type, latestVersion: 1 })),
    execution: { total: project.plan.length, completed: project.done, inProgress: 0, rejected: 0, blocked: 0 },
    executionStatus: project.paused ? 'paused' : project.done === blockAt ? 'blocked' : project.started ? 'running' : 'idle',
    tokensUsed: project.tokensUsed, tokenBudget: project.tokenBudget,
  })
  const time = (minutes) => new Date(Date.UTC(2026, 0, 1, 10, minutes)).toISOString()
  const runs = () => project.plan.slice(0, project.done).map((s) => ({
    id: `r${s.number}`, agent: 'code_generator', stepId: `s${s.number}`, provider: project.used.provider, model: project.used.model, status: 'succeeded', inputTokens: 1_000, outputTokens: 100,
    costEstimate: 0.01, toolCallCount: 5, createdAt: time(s.number), completedAt: time(s.number + 1),
    ...(newer ? { usage: { inputTokens: 1_000, uncachedInputTokens: 200, cachedInputTokens: 700, cacheWriteTokens: 100, outputTokens: 100, cost: 0.01 } } : {}),
  }))
  const answer = (method, path, body) => {
    const url = path.split('?')[0].replace('/api/projects/p1', '')
    if (path === '/api/llm/providers') return [{ provider: 'fake', usable: true, reason: 'keyless', defaultModel: 'fake-1', connections: [] }, { provider: 'anthropic', usable: true, reason: 'system_key', defaultModel: 'd', connections: [] }]
    if (path === '/api/projects') return Object.assign(project, { tokenBudget: body.tokenBudget, llm: body.llm })
    if (url === '' && method === 'PATCH') return takesParallel ? Object.assign(project, body) : project
    if (url === '') return project
    if (url === '/state') {
      if (project.started && !project.paused) {
        if (project.done < project.plan.length && project.done !== blockAt) project.done++
        else if (blockAt < 0) project.done = project.plan.length
        onPoll(project)
      }
      return state()
    }
    if (url === '/phase/advance') {
      project.phase = phases[phases.indexOf(project.phase) + 1]
      if (drafted[project.phase]) project.artifacts[drafted[project.phase]] = 'by the agent'
      return { state: state(), gate: null }
    }
    if (/^\/artifacts\/[^/]+\/approve$/.test(url)) return {}
    if (url.startsWith('/artifacts/')) {
      const type = url.split('/')[2]
      project.artifacts[type] = body.content
      if (type !== 'implementation_plan') return { id: type, content: body.content }
      project.plan = readPlanDocument(body.content)
      return { id: type, content: `# Implementation plan\n\n${planDocument(newer ? project.plan : withoutNewFields(project.plan))}` }
    }
    if (url === '/settings/llm') return (project.llm = { ...project.llm, ...body })
    if (url === '/execution/start') return (project.started = true), (project.used = { provider: project.llm.provider, model: project.llm.defaultModel }), {}
    if (url === '/execution/pause') return (project.paused = true), {}
    if (url === '/execution/steps') return { steps: project.plan.map((s) => ({ id: `s${s.number}`, number: s.number, title: s.title, status: s.number <= project.done ? 'completed' : 'pending', completedAt: s.number <= project.done ? time(s.number + 1) : null })) }
    if (url.endsWith('/attempts')) {
      const done = Number(url.match(/s(\d+)/)[1]) <= project.done
      return done ? [{ outcome: 'accepted', violations: [], toolCalls: [], ...(newer ? { continuations: 0, conversations: [{ toolCallCount: 5 }] } : {}) }] : []
    }
    if (url === '/pipeline-runs' && newer) return [{ id: 'pr1' }]
    if ((url === '/runs' && !newer) || (path.startsWith('/api/pipeline-runs/pr1/agent-runs') && newer)) return { items: runs(), total: runs().length }
    return undefined
  }
  const call = async (method, path, body) => {
    calls.push({ method, path, body })
    if (path === '/api/me/preferences') throw Object.assign(new Error('refused'), { status: newer ? 403 : 404 })
    const json = answer(method, path, body)
    if (json === undefined) throw Object.assign(new Error(`404 ${method} ${path}`), { status: 404 })
    return structuredClone(json)
  }
  return { call, calls, project }
}

const start = (instance, label, stop = createStop()) => {
  let now = Date.UTC(2026, 0, 1)
  return runBenchmark({ label, provider: 'anthropic', model: 'm', tokenBudget: 9_000, timeoutHours: 1 }, { call: instance.call, stop, log: () => {}, sleep: async (ms) => void (now += ms), clock: () => now })
}

test('FR639 a 1.0.0 run gets the plan without the new fields and says what 1.0.0 does not report', async () => {
  const instance = pretendInstance({ newer: false })
  const measured = await start(instance, '1.0.0')
  assert.equal(measured.status, 'completed')
  assert.ok(samePlan(instance.project.plan, withoutNewFields(steps)))
  assert.equal(instance.project.artifacts.technical_specification, specification)
  assert.equal(measured.totals.uncached, 12_000)
  assert.deepEqual([measured.totals.cached, measured.totals.cacheWrites, measured.totals.continuations], [NOT_REPORTED, NOT_REPORTED, NOT_REPORTED])
  assert.equal(measured.maxToolCalls, 25)
  assert.deepEqual(instance.calls.find((c) => c.path === '/api/projects').body.llm, { provider: 'fake', defaultModel: 'fake-1' })
  assert.equal(instance.calls.find((c) => c.path === '/api/projects').body.tokenBudget, 9_000)
  assert.equal(instance.project.llm.provider, 'fake', 'the review after the last step is not paid for')
})

test('FR639 a 1.1.0 run at 3 sets the parallel setting and sends the new fields', async () => {
  const instance = pretendInstance({ newer: true })
  const measured = await start(instance, '1.1.0-n3')
  assert.equal(instance.project.maxParallelSteps, 3)
  assert.ok(samePlan(instance.project.plan, steps))
  assert.deepEqual([measured.totals.uncached, measured.totals.cached, measured.totals.cacheWrites, measured.totals.continuations], [2_400, 8_400, 1_200, 0])
  assert.equal(measured.inputHash, input.hash)
})

test('FR639 the wrong version, or a parallel setting that is not taken, stops before a step runs', async () => {
  const old = pretendInstance({ newer: false })
  await assert.rejects(start(old, '1.1.0-n1'), /older than 1\.1\.0/)
  assert.ok(!old.calls.some((c) => c.method === 'POST'))
  const deaf = pretendInstance({ newer: true, takesParallel: false })
  await assert.rejects(start(deaf, '1.1.0-n3'), /3 steps at once/)
  assert.ok(!deaf.calls.some((c) => c.path.endsWith('/execution/start')))
})

test('FR639 stopping pauses execution and returns what was measured', async () => {
  const stop = createStop()
  const instance = pretendInstance({ newer: true, onPoll: (p) => p.done === 4 && stop.request() })
  const measured = await start(instance, '1.1.0-n1', stop)
  assert.equal(measured.status, 'stopped')
  assert.ok(instance.project.paused)
  assert.equal(measured.steps.filter((s) => s.status === 'completed').length, 4)
})

test('FR639 a blocked step ends the run, and a failure while waiting pauses it', async () => {
  assert.equal((await start(pretendInstance({ newer: true, blockAt: 5 }), '1.1.0-n1')).status, 'blocked')
  const instance = pretendInstance({ newer: true, onPoll: () => { throw new Error('the instance is gone') } })
  await assert.rejects(start(instance, '1.1.0-n1'), /the instance is gone.*was paused/)
  assert.ok(instance.project.paused)
})
