import type { Schemas } from '../../api/client'
import { authDb } from './auth'
import { connectionsDb, type StoredCredential } from './connections'
import { isLlmProviderEnabled, llmDb } from './llm'
import { problem } from './problem'
import { projectsDb, type LlmSettings, type StoredProject } from './projects/store'
import { userPacksDb, type MockAgent } from './user-pack-store'

/**
 * FR-606–FR-610 (1.1.0): a project's LLM settings as the API derives them: the agents' own choices (Build agents in the
 * settings, an engine project's pack agents in its pack), one bound connection per provider, and the start check.
 */

type Provider = Schemas['LlmProvider']
type Binding = Schemas['LlmBindingDto']
type Choice = Schemas['AgentLlmChoiceDto']
export type RefusedAgents = NonNullable<Schemas['HttpValidationProblemDetails']['agents']>

/** The seven Build agents that may have a provider and model of their own (`build_fix` follows `code_review`). */
export const buildAgentKeys = ['idea_refinement', 'spec_generator', 'plan_generator', 'code_generator', 'code_review', 'stack_analyst', 'stack_advisor'] as const

const keyless = (p: Provider) => p === 'ollama' || p === 'fake'

/** The binding as the API shows it, from one of the caller's connections. */
export function bindingOf(c: StoredCredential): Binding {
  const user = authDb.users.find((u) => u.id === c.userId)
  return {
    credentialId: c.id,
    provider: c.provider,
    label: c.label,
    last4: c.last4,
    status: c.status,
    boundBy: { id: c.userId, name: user?.name ?? 'Unknown' },
  }
}

/** `project`'s other bindings without `provider`'s. */
export function unbindOther(project: StoredProject, provider: Provider) {
  project.llm.otherBindings = Object.fromEntries(Object.entries(project.llm.otherBindings ?? {}).filter(([p]) => p !== provider))
}

/** The connection the project binds for `provider`: the default provider's `binding`, else `otherBindings`. */
export function bindingFor(project: StoredProject, provider: Provider): Binding | null {
  if (provider === project.llm.provider) {
    return project.llm.binding?.provider === provider ? project.llm.binding : null
  }
  return project.llm.otherBindings?.[provider] ?? null
}

/** Binds `c` for its provider: as the default provider's binding, or as another provider's (FR-607). */
export function bindForProvider(project: StoredProject, c: StoredCredential) {
  if (c.provider === project.llm.provider) {
    project.llm.binding = bindingOf(c)
    project.llm.hasApiKey = true
  } else {
    project.llm.otherBindings = { ...project.llm.otherBindings, [c.provider]: bindingOf(c) }
  }
}

/** Whether agents on `provider` can run: enabled, and keyless, an allowed system key or a usable bound connection. */
export function providerConfigured(project: StoredProject, provider: Provider): boolean {
  if (!isLlmProviderEnabled(provider)) {
    return false
  }
  if (keyless(provider) || projectsDb.providers.some((p) => p.provider === provider && p.configured)) {
    return true
  }
  const binding = bindingFor(project, provider)
  return binding !== null && binding.status !== 'invalid'
}

/** The agents' own choices: a Build project's settings, or (FR-609) an engine project's pack agents. */
export function agentChoices(project: StoredProject): Record<string, Choice> {
  if (project.kind !== 'engine') {
    return project.llm.agents
  }
  const pack = userPacksDb.packs.find((p) => p.projectId === project.id)
  return Object.fromEntries((pack?.agents ?? []).flatMap((a) => (a.llm ? [[a.key, a.llm] as const] : [])))
}

/** GET …/settings/llm: the stored settings plus `agentKeys` (Build only, FR-608) and `connections` per provider in use. */
export function projectLlmDto(project: StoredProject, canBind: boolean, providers: LlmSettings['providers']): LlmSettings {
  const choices = agentChoices(project)
  const used = new Set<Provider>([project.llm.provider])
  for (const c of Object.values(choices)) {
    used.add(c.provider)
  }
  for (const p of Object.keys(project.llm.otherBindings ?? {})) {
    used.add(p as Provider)
  }
  const stored: Partial<StoredProject['llm']> = { ...project.llm }
  delete stored.otherBindings
  return {
    ...(stored as Omit<StoredProject['llm'], 'otherBindings'>),
    agents: project.kind === 'engine' ? {} : project.llm.agents,
    agentKeys: project.kind === 'engine' ? [] : [...buildAgentKeys],
    connections: [...used].map((provider) => ({
      provider,
      isDefault: provider === project.llm.provider,
      configured: providerConfigured(project, provider),
      binding: bindingFor(project, provider),
      usedBy: Object.entries(choices)
        .filter(([, c]) => c.provider === provider)
        .map(([agent]) => agent),
    })),
    hasApiKey: project.llm.binding !== null,
    canBind,
    providers,
  }
}

const retired = (c: Choice) => llmDb.catalogs[c.provider].some((m) => m.id === c.model && m.retired)

/**
 * FR-610: the start check. A choice on a provider with no usable connection refuses with PROVIDER_NOT_CONFIGURED, a
 * retired model with MODEL_UNAVAILABLE; both name the agents. `agents` limits it to the agents the start runs (all
 * when omitted). `null`: the start may go ahead.
 */
export function llmStartRefusal(project: StoredProject, agents?: readonly string[]): Response | null {
  const own = agentChoices(project)
  const choices = Object.entries(own).filter(([agent]) => agents === undefined || agents.includes(agent))
  // The agents on the project default, when its provider has no usable connection (Ollama and Fake need no key).
  const onDefault = (agents ?? (project.kind === 'engine' ? [] : buildAgentKeys)).filter((agent) => !(agent in own))
  if (llmDb.checkDefaultProvider && onDefault.length > 0 && !providerConfigured(project, project.llm.provider)) {
    const d = { provider: project.llm.provider, model: project.llm.defaultModel }
    return llmRefused('PROVIDER_NOT_CONFIGURED', [
      ...onDefault.map((agent) => ({ agent, ...d })),
      ...choices.filter(([, c]) => !providerConfigured(project, c.provider)).map(([agent, c]) => ({ agent, ...c })),
    ])
  }
  const missing = choices.filter(([, c]) => !providerConfigured(project, c.provider))
  if (missing.length > 0) {
    return llmRefused('PROVIDER_NOT_CONFIGURED', missing.map(([agent, c]) => ({ agent, ...c })))
  }
  const old = choices.filter(([, c]) => retired(c))
  return old.length > 0 ? llmRefused('MODEL_UNAVAILABLE', old.map(([agent, c]) => ({ agent, ...c }))) : null
}

/** A 409 refusal naming `agents` (FR-610), as run starts and the settings answer it. */
export function llmRefused(code: 'PROVIDER_NOT_CONFIGURED' | 'MODEL_UNAVAILABLE', agents: RefusedAgents): Response {
  const detail = agents.map((a) => `${a.agent}: ${code === 'MODEL_UNAVAILABLE' ? a.model : a.provider}`).join(', ')
  return problem(409, code, detail, { agents })
}

/**
 * PATCH …/settings/llm `connections` and `agents` (FR-607), after the default provider's own fields: binds each
 * connection given (or unbinds), then replaces the agents' choices, binding the caller's newest valid connection for a
 * provider with none. `provider` is the (new) default provider. Returns the refusal, or `null` once applied.
 */
export function applyAgentLlm(project: StoredProject, body: Schemas['UpdateLlmSettingsRequest'], userId: string): Response | null {
  for (const c of body.connections ?? []) {
    if (c.credentialId === null || c.credentialId === undefined) {
      if (c.provider === project.llm.provider) project.llm.binding = null
      else unbindOther(project, c.provider)
      continue
    }
    const credential = connectionsDb.credentials.find((x) => x.id === c.credentialId)
    if (!credential) {
      return problem(404, 'NOT_FOUND', 'The connection was not found.')
    }
    if (credential.userId !== userId) {
      return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connection.')
    }
    if (credential.provider !== c.provider) {
      return problem(400, 'VALIDATION', 'The connection is for another provider.', { errors: { connections: ['The connection must be for its provider.'] } })
    }
    bindForProvider(project, credential)
  }
  if (body.agents === null || body.agents === undefined) {
    return null
  }
  if (project.kind === 'engine') {
    return problem(400, 'VALIDATION', 'Engine project agents choose their LLM in the pack.', { errors: { agents: ['Engine projects have no Build agents.'] } })
  }
  const entries = Object.entries(body.agents)
  const unknown = entries.find(([agent]) => !buildAgentKeys.some((k) => k === agent))
  if (unknown) {
    return problem(400, 'VALIDATION', 'Unknown agent.', { errors: { [`agents.${unknown[0]}`]: ['Not an agent of this project.'] } })
  }
  const blank = entries.find(([, c]) => c.model.trim() === '')
  if (blank) {
    return problem(400, 'VALIDATION', 'Choose a model.', { errors: { [`agents.${blank[0]}.model`]: ['Choose a model.'] } })
  }
  const missing: RefusedAgents = []
  for (const [agent, c] of entries) {
    if (providerConfigured(project, c.provider)) continue
    const own = connectionsDb.credentials.find((x) => x.userId === userId && x.provider === c.provider && x.status !== 'invalid')
    if (own) bindForProvider(project, own)
    else missing.push({ agent, ...c })
  }
  if (missing.length > 0) {
    return llmRefused('PROVIDER_NOT_CONFIGURED', missing)
  }
  const newlyRetired = entries.filter(([agent, c]) => retired(c) && project.llm.agents[agent]?.model !== c.model)
  if (newlyRetired.length > 0) {
    return llmRefused('MODEL_UNAVAILABLE', newlyRetired.map(([agent, c]) => ({ agent, ...c })))
  }
  project.llm.agents = Object.fromEntries(entries.map(([agent, c]) => [agent, { provider: c.provider, model: c.model.trim() }]))
  return null
}

/**
 * FR-609: an agent body's LLM fields: `llm` wins (its model shown in `model`); `useProjectDefault` clears the choice; a
 * bare `model` is kept with a warning; an update with none of them keeps the saved choice.
 */
export function agentLlm(body: Record<string, unknown>, previous?: MockAgent): Pick<MockAgent, 'model' | 'llm' | 'llmWarning'> {
  const llm = body.llm as MockAgent['llm'] | undefined
  if (llm) {
    return { model: llm.model, llm: { provider: llm.provider, model: llm.model }, llmWarning: null }
  }
  if (body.useProjectDefault === true) {
    return { model: null, llm: null, llmWarning: null }
  }
  const model = typeof body.model === 'string' && body.model !== '' ? body.model : null
  if (previous && llm === undefined && model === null) {
    return { model: previous.model, llm: previous.llm, llmWarning: previous.llmWarning }
  }
  return { model, llm: null, llmWarning: model === null ? null : `${model} isn't in the model catalog, so it runs on the project's provider.` }
}
