// FR-639: one benchmark run over the API. Puts the fixed specification and plan in place, starts execution, waits, and measures.
// `call` is lib/api.mjs's; `sleep` and `log` are passed in, so the tests run it against a pretend instance.
import { loadInput, planDocument, readPlanDocument, samePlan, withoutNewFields, MAX_FILES_PER_STEP } from './plan.mjs'
import { measure, TOOL_CALLS_1_0_0 } from './measure.mjs'

export const LABELS = { '1.0.0': 1, '1.1.0-n1': 1, '1.1.0-n2': 2, '1.1.0-n3': 3 }
/** Tokens, every kind counted. 1.1.0 sends more tokens in all (more turns), most of them cached. */
export const defaultBudget = (label) => (label === '1.0.0' ? 12_000_000 : 40_000_000)

const POLL_MS = 5_000
const IDLE_LIMIT_MS = 90_000
const MINUTE = 60_000

/** Set `requested` to stop: execution is paused and what was measured so far is returned. */
export const createStop = () => {
  let wake
  const stop = { requested: false, signal: new Promise((resolve) => (wake = resolve)) }
  stop.request = () => {
    stop.requested = true
    wake()
  }
  return stop
}

/** Which version answers: GET /api/me/preferences came with 1.1.0. It wants a browser session, so a token gets 403 there and 404 before. */
async function isNew(call) {
  try {
    await call('GET', '/api/me/preferences')
    return true
  } catch (error) {
    if (error.status === 403) return true
    if (error.status === 404) return false
    throw error
  }
}

/** The provider choice as both versions take it. A connection's id is sent, never its key. */
export function chooseProvider(providers, provider, connection) {
  const found = providers.find((p) => p.provider === provider)
  if (!found) throw new Error(`This instance has no provider '${provider}'.`)
  if (connection) {
    if (!found.connections.some((c) => c.id === connection)) throw new Error(`You have no ${provider} connection with that id.`)
    return { provider, credentialId: connection }
  }
  if (!found.usable) throw new Error(`Connect ${provider} in Tevrin first (Settings, Connections).`)
  if (found.reason !== 'own_connection') return { provider }
  if (found.connections.length > 1) throw new Error(`You have ${found.connections.length} ${provider} connections. Choose one with --connection: ${found.connections.map((c) => `${c.id} (${c.label})`).join(', ')}`)
  return { provider, credentialId: found.connections[0].id }
}

/**
 * @param {{ label: string, provider: string, model: string, tokenBudget: number, connection?: string, timeoutHours: number }} options
 * @param {{ call: Function, stop: ReturnType<typeof createStop>, log: (line: string) => void, sleep: (ms: number) => Promise<void>, clock?: () => number }} deps
 */
export async function runBenchmark(options, { call, stop, log, sleep, clock = Date.now }) {
  const { label, provider, model } = options
  const input = loadInput()
  const steps = label === '1.0.0' ? withoutNewFields(input.steps) : input.steps
  const wait = (ms) => Promise.race([sleep(ms), stop.signal])
  const stopIfAsked = () => {
    if (stop.requested) throw new Error('Stopped before execution started; nothing was spent on steps.')
  }

  // Everything that can be wrong is checked before a project exists.
  const newer = await isNew(call)
  if (newer === (label === '1.0.0')) throw new Error(`The label is ${label}, but the instance is ${newer ? '1.1.0' : 'older than 1.1.0'}.`)
  const providers = await call('GET', '/api/llm/providers')
  const chosen = chooseProvider(providers, provider, options.connection)
  const fake = providers.find((p) => p.provider === 'fake' && p.usable)
  // The agents before execution write drafts that are replaced, so the free Fake provider writes them when the instance has it.
  const setup = fake ? { provider: 'fake', defaultModel: fake.defaultModel } : { ...chosen, defaultModel: model }
  log(fake ? 'The drafts that get replaced are written by the Fake provider, for free.' : `This instance has no Fake provider: ${provider} also writes a specification and a plan that get replaced. They aren't in the result.`)

  const project = await call('POST', '/api/projects', {
    name: `Build benchmark ${label} ${new Date(clock()).toISOString().slice(0, 16)}`,
    idea: input.request,
    approvalMode: 'autonomous', // no gate before execution; artifacts are still approved below, as an Owner does
    maxFilesPerStep: MAX_FILES_PER_STEP,
    maxReviewCycles: 1,
    maxBuildFixAttempts: 0,
    tokenBudget: options.tokenBudget,
    source: 'scratch',
    initialVersion: '0.1.0',
    git: { mode: 'local', defaultBranch: 'main' },
    llm: setup,
  })
  const path = `/api/projects/${project.id}`
  log(`Project ${project.id}, with a budget of ${options.tokenBudget.toLocaleString('en-US')} tokens.`)
  await setParallel(call, path, LABELS[label])

  await saveAndApprove(call, path, 'project_request', input.request)
  await advance(call, path, 'specification')
  await agentDraft('technical_specification')
  await saveAndApprove(call, path, 'technical_specification', input.specification)
  await advance(call, path, 'planning')
  await agentDraft('implementation_plan')
  const saved = await saveAndApprove(call, path, 'implementation_plan', planDocument(steps))
  if (!samePlan(readPlanDocument(saved.content), steps)) throw new Error('The instance changed the plan while saving it, so the runs would not be comparable.')
  await advance(call, path, 'execution')
  await useProvider(call, path, { chosen, model, newer, fake, provider })
  stopIfAsked()

  log(`The fixed specification and plan are in place. Execution starts on ${provider} ${model}.`)
  let status
  try {
    await call('POST', `${path}/execution/start`)
    status = await waitForSteps()
  } catch (error) {
    // Never leave a run spending without anyone watching it.
    await call('POST', `${path}/execution/pause`).catch(() => log(`WARNING: pausing failed. Pause project ${project.id} on its Execution page.`))
    error.message += ` Execution of project ${project.id} was paused.`
    throw error
  }
  if (status === 'completed') await preventReview()
  return collect({ ...options, projectId: project.id, status }, { call })

  /** Waits for the agent's own draft, so it can't arrive after ours; goes on without it when the agent failed. */
  async function agentDraft(type) {
    const end = clock() + 20 * MINUTE
    while (clock() < end) {
      stopIfAsked()
      const { artifacts } = await call('GET', `${path}/state`)
      if (artifacts.some((a) => a.type === type && a.latestVersion)) return
      const own = (await agentRuns(call, project.id, newer)).filter((r) => r.agent === (type === 'implementation_plan' ? 'plan_generator' : 'spec_generator'))
      if (own.length && own.every((r) => r.status === 'failed' || r.status === 'cancelled')) return
      await wait(2_000)
    }
    throw new Error(`No ${type} draft after 20 minutes. Are the instance's background jobs running?`)
  }

  async function waitForSteps() {
    const end = clock() + options.timeoutHours * 60 * MINUTE
    let shown = ''
    let idleSince
    for (;;) {
      if (stop.requested || clock() > end) {
        await call('POST', `${path}/execution/pause`)
        log('Execution is paused. A step that is running now still finishes, and costs, on the server.')
        return stop.requested ? 'stopped' : 'timed out'
      }
      const { execution, executionStatus, tokensUsed, tokenBudget } = await call('GET', `${path}/state`)
      const line = `${execution.completed} of ${execution.total} steps done, ${execution.inProgress} running, ${execution.rejected} to retry`
      if (line !== shown) log(`${line}, ${tokensUsed.toLocaleString('en-US')} tokens`)
      shown = line
      if (execution.total > 0 && execution.completed === execution.total) return 'completed'
      if (executionStatus === 'blocked') return 'blocked'
      if (executionStatus === 'paused') return 'paused'
      if (executionStatus === 'idle') {
        idleSince ??= clock()
        if (tokenBudget && tokensUsed >= tokenBudget) return 'out of budget'
        if (clock() - idleSince > IDLE_LIMIT_MS) return 'failed'
      } else idleSince = undefined
      // The review starts a few seconds after the last step, so the end is watched closely.
      await wait(execution.completed >= execution.total - 1 ? 1_000 : POLL_MS)
    }
  }

  /** The review follows by itself. It isn't measured, so it gets the Fake provider, or no budget. */
  async function preventReview() {
    try {
      if (provider === 'fake') return
      if (fake) await call('PATCH', `${path}/settings/llm`, { provider: 'fake', defaultModel: fake.defaultModel, ...(newer ? { agents: {} } : { modelsByAgent: {} }) })
      else await call('PATCH', path, { tokenBudget: 1_000 })
    } catch (error) {
      log(`WARNING: the review may still run on ${provider}: ${error.message}`)
    }
  }
}

async function setParallel(call, path, parallel) {
  if (parallel > 1) await call('PATCH', path, { maxParallelSteps: parallel })
  const { maxParallelSteps } = await call('GET', path)
  if ((maxParallelSteps ?? 1) !== parallel) throw new Error(`The instance didn't take the setting of ${parallel} steps at once. Nothing was spent on a paid step.`)
}

async function saveAndApprove(call, path, type, content) {
  const saved = await call('POST', `${path}/artifacts/${type}`, { content })
  if (type !== 'implementation_plan' && saved.content.replaceAll('\r\n', '\n').trim() !== content) throw new Error(`The instance changed the ${type} while saving it.`)
  await call('POST', `${path}/artifacts/${saved.id}/approve`, {})
  return saved
}

async function advance(call, path, phase) {
  const { state, gate } = await call('POST', `${path}/phase/advance`, {})
  if (gate || state.phase !== phase) throw new Error(`Expected the project to move to ${phase}, but it is in ${state.phase}${gate ? ` and waits for a ${gate.type} gate` : ''}.`)
}

/** The paid provider for the steps, named for the code generator itself, because an instance can have a default model for each agent. */
async function useProvider(call, path, { chosen, model, newer, fake, provider }) {
  const body = newer
    ? { agents: { code_generator: { provider, model }, ...(fake ? { code_review: { provider: 'fake', model: fake.defaultModel } } : {}) } }
    : { modelsByAgent: { codeGenerator: model } }
  const saved = await call('PATCH', `${path}/settings/llm`, { ...chosen, defaultModel: model, ...body })
  if (saved.provider !== provider || saved.defaultModel !== model) throw new Error('The instance didn\'t take the provider and model.')
}

/** Every agent run of the project. The list moved in 1.1.0 (FR-612). */
async function agentRuns(call, projectId, newer) {
  let base = `/api/projects/${projectId}/runs`
  if (newer) {
    const [run] = await call('GET', `/api/projects/${projectId}/pipeline-runs`)
    if (!run) return []
    base = `/api/pipeline-runs/${run.id}/agent-runs`
  }
  const items = []
  for (let page = 1; ; page++) {
    const answer = await call('GET', `${base}?page=${page}&limit=100`)
    items.push(...answer.items)
    if (answer.items.length === 0 || items.length >= answer.total) return items
  }
}

/** The result of a benchmark project, now. Also used by `--collect` for a project whose script was closed. */
export async function collect({ label, provider, model, projectId, status, tokenBudget }, { call }) {
  const path = `/api/projects/${projectId}`
  const newer = label !== '1.0.0'
  const input = loadInput()
  const project = await call('GET', path)
  const { steps } = await call('GET', `${path}/execution/steps?planType=implementation_plan`)
  const sent = newer ? input.steps : withoutNewFields(input.steps)
  if (steps.length !== sent.length || steps.some((s, i) => s.title !== sent[i].title)) throw new Error('This project doesn\'t have the benchmark\'s plan.')
  const attempts = Object.fromEntries(await Promise.all(steps.map(async (s) => [s.id, await call('GET', `${path}/execution/steps/${s.id}/attempts`)])))
  const maxToolCalls = newer ? project.maxStepToolCalls : TOOL_CALLS_1_0_0
  return {
    label,
    status: status ?? (steps.every((s) => s.status === 'completed') ? 'completed' : steps.some((s) => s.status === 'blocked') ? 'blocked' : 'incomplete'),
    provider,
    model,
    parallel: LABELS[label],
    maxToolCalls,
    tokenBudget: tokenBudget ?? project.tokenBudget,
    projectId,
    inputHash: input.hash,
    measuredAt: new Date().toISOString(),
    ...measure({ steps, attempts, runs: await agentRuns(call, projectId, newer), maxToolCalls, reportsContinuations: newer, provider, model }),
  }
}
