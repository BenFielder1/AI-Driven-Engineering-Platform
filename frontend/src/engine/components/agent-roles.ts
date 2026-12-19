import type { Schemas } from '../../api/client'
import { providerLabel } from '../../lib/errors'
import { engineRunStatus, type Status } from '../../lib/status'
import type { PipelineDefinition, RunGate, RunStage, StageDefinition, TimelineItem } from '../api/types'
import { formatPromptVersion, humanise } from '../format'

/**
 * FR-569: agent role cards as data. A role is built from what the API returns, and only that:
 * - a definition (`PipelineDefinitionDto`): the stages an agent runs in, the artefacts those stages read and write, the
 *   gates that check its work (a gate on its stage, or one that approves its output) and its handoffs (the agents the
 *   next stages run, and conversation partners);
 * - a user pack's agent and tools (`PackAgentDto`, `PackToolDto`): its title, purpose, model, prompt version and its
 *   tools with their tiers;
 * - a run's timeline (`agent_run` entries): the model and prompt version the agent last ran with.
 * No endpoint returns an agent's provider, or an official pack's agent purpose, model or tools (logged for 1.1.0), so
 * those rows stay empty and the card leaves them out.
 */

export type ToolTier = Schemas['ToolTier']

export interface RoleRef {
  key: string
  title: string
}
export interface RoleTool extends RoleRef {
  /** `null` when the tool isn't one of the pack's (a removed or misspelt key). */
  tier: ToolTier | null
}
export interface RoleHandoff extends RoleRef {
  /** How the work passes: the next stage, or a conversation. */
  via: 'next' | 'conversation'
  /** A conversation partner's role, when the definition names it. */
  role?: string
}

export interface AgentRole {
  key: string
  title: string
  purpose: string | null
  model: string | null
  provider: string | null
  promptVersion: string | null
  /** `null` when nothing the API returned says (an official pack's agents); `[]` when the agent has no tools. */
  tools: RoleTool[] | null
  /** The stages that run the agent (ids and titles). */
  stages: RoleRef[]
  reads: RoleRef[]
  writes: RoleRef[]
  gates: RoleRef[]
  /** The ids of the stages whose gates check the agent (a gate type can sit on several stages). */
  gateStages: string[]
  handoffs: RoleHandoff[]
}

/** A user pack's agent and tool, as much of `PackAgentDto` and `PackToolDto` as a card needs. */
export type PackAgentLike = Pick<Schemas['PackAgentDto'], 'key' | 'title' | 'description' | 'model' | 'promptVersion' | 'tools'> &
  Partial<Pick<Schemas['PackAgentDto'], 'llm'>>
export type PackToolLike = Pick<Schemas['PackToolDto'], 'key' | 'title' | 'tier'>

const emptyRole = (key: string): AgentRole => ({
  key,
  title: humanise(key),
  purpose: null,
  model: null,
  provider: null,
  promptVersion: null,
  tools: null,
  stages: [],
  reads: [],
  writes: [],
  gates: [],
  gateStages: [],
  handoffs: [],
})

function addRef<T extends RoleRef>(list: T[], ref: T) {
  if (!list.some((r) => r.key === ref.key)) {
    list.push(ref)
  }
}

/** A definition's stages, with a parallel group's branch stages after the group. */
export const flatStages = (definition: PipelineDefinition): StageDefinition[] =>
  definition.stages.flatMap((s) => [s, ...(s.branches ?? []).flatMap((b) => b.stages)])

/** Every agent a stage runs: its own, a fan-out's, a conversation's, a variants stage's picker and a map's agents. */
export function stageAgents(stage: StageDefinition): string[] {
  const keys = [
    stage.agentKey,
    ...(stage.fanOut?.agents ?? []),
    ...(stage.conversation?.participants.map((p) => p.agent) ?? []),
    stage.variants?.selectAgent,
    stage.map?.agent,
    stage.map?.reduceAgent,
  ]
  return keys.filter((k, i): k is string => typeof k === 'string' && k !== '' && keys.indexOf(k) === i)
}

/** The forward transitions (`on_success`, `next`); a reject or loop goes back, so it isn't a handoff. */
const forward = (stage: StageDefinition) => stage.transitions.filter((t) => t.kind === 'on_success' || t.kind === 'next').map((t) => t.to)

/** The agents that take over after `stage`, looking through stages that run no agent (gates, manual and code stages). */
function nextAgents(stage: StageDefinition, byId: ReadonlyMap<string, StageDefinition>): string[] {
  const found: string[] = []
  const seen = new Set<string>([stage.id])
  const queue = forward(stage)
  while (queue.length > 0) {
    const id = queue.shift()
    if (id === undefined || seen.has(id)) {
      continue
    }
    seen.add(id)
    const next = byId.get(id)
    if (!next) {
      continue
    }
    const agents = stageAgents(next)
    if (agents.length > 0) {
      found.push(...agents.filter((a) => !found.includes(a)))
    } else {
      queue.push(...forward(next))
    }
  }
  return found
}

/**
 * FR-569: one role per agent the definitions run, in order of first appearance. Pass the definitions a pack's
 * pipelines compile to; roles from several pipelines merge by agent key.
 */
export function rolesFromDefinitions(definitions: readonly PipelineDefinition[]): AgentRole[] {
  const roles = new Map<string, AgentRole>()
  const role = (key: string) => {
    let r = roles.get(key)
    if (!r) {
      r = emptyRole(key)
      roles.set(key, r)
    }
    return r
  }
  for (const definition of definitions) {
    const stages = flatStages(definition)
    const byId = new Map(stages.map((s) => [s.id, s]))
    const artifact = (key: string): RoleRef => ({ key, title: definition.artifacts.find((a) => a.key === key)?.title ?? humanise(key) })
    for (const stage of stages) {
      for (const key of stageAgents(stage)) {
        const r = role(key)
        addRef(r.stages, { key: stage.id, title: stage.title })
        for (const input of stage.inputs) {
          addRef(r.reads, artifact(input))
        }
        if (stage.output) {
          addRef(r.writes, artifact(stage.output))
        }
        for (const next of nextAgents(stage, byId)) {
          if (next !== key) {
            addRef(r.handoffs, { key: next, title: humanise(next), via: 'next' })
          }
        }
        for (const p of stage.conversation?.participants ?? []) {
          if (p.agent !== key) {
            addRef(r.handoffs, { key: p.agent, title: humanise(p.agent), via: 'conversation', role: p.role })
          }
        }
      }
    }
    // A gate checks an agent when it sits on the agent's stage or approves an artefact the agent writes.
    for (const stage of stages) {
      if (!stage.gate) {
        continue
      }
      const gate: RoleRef = { key: stage.gate.type, title: humanise(stage.gate.type) }
      for (const r of roles.values()) {
        const onStage = r.stages.some((s) => s.key === stage.id)
        const approvesOutput = stage.gate.approves !== null && r.writes.some((w) => w.key === stage.gate?.approves)
        if (onStage || approvesOutput) {
          addRef(r.gates, gate)
          if (!r.gateStages.includes(stage.id)) {
            r.gateStages.push(stage.id)
          }
        }
      }
    }
  }
  return [...roles.values()]
}

/**
 * FR-569: a user pack's details on the roles: title, purpose, model, prompt version and tools with their tiers.
 * Pack agents no pipeline runs yet get a card of their own, after the others.
 */
export function withPackAgents(roles: readonly AgentRole[], agents: readonly PackAgentLike[], tools: readonly PackToolLike[]): AgentRole[] {
  const toolOf = (key: string): RoleTool => {
    const tool = tools.find((t) => t.key === key)
    return { key, title: tool?.title ?? humanise(key), tier: tool?.tier ?? null }
  }
  const merged = roles.map((r) => ({ ...r }))
  for (const agent of agents) {
    let r = merged.find((x) => x.key === agent.key)
    if (!r) {
      r = emptyRole(agent.key)
      merged.push(r)
    }
    r.title = agent.title || r.title
    r.purpose = agent.description.trim() || null
    // FR-609: the agent's own LLM choice (provider and model); validator, veto and branch agents show their own.
    r.model = agent.llm?.model ?? agent.model ?? r.model
    r.provider = agent.llm ? providerLabel(agent.llm.provider) : r.provider
    r.promptVersion = formatPromptVersion(String(agent.promptVersion))
    r.tools = agent.tools.map(toolOf)
  }
  const titles = new Map(merged.map((r) => [r.key, r.title]))
  return merged.map((r) => ({ ...r, handoffs: r.handoffs.map((h) => ({ ...h, title: titles.get(h.key) ?? h.title })) }))
}

/** FR-569 on a run page: the model and prompt version each agent last ran with, from the loaded timeline entries. */
export function withRunAgents(roles: readonly AgentRole[], items: readonly TimelineItem[]): AgentRole[] {
  return roles.map((r) => {
    const runs = items.filter((i) => i.kind === 'agent_run' && i.agentKey === r.key)
    const last = runs.at(-1)
    if (!last) {
      return r
    }
    return {
      ...r,
      model: last.model ?? r.model,
      promptVersion: last.promptVersion ? formatPromptVersion(last.promptVersion) : r.promptVersion,
    }
  })
}

/**
 * FR-569, §4.127: an agent's state on a run page. When a pending gate checks its work (a gate on its stage, or on a
 * stage whose gate checks it, such as a review stage approving its output): "Waiting for you" (filled) if the viewer
 * may decide it, else "Waiting for approval". Otherwise "Working" while one of its stages is active, and `null` when
 * it isn't working.
 */
export function agentRoleStatus(
  role: Pick<AgentRole, 'stages' | 'gates' | 'gateStages' | 'writes'>,
  stages: readonly Pick<RunStage, 'id' | 'state'>[],
  gates: readonly RunGate[],
  canAct: (gate: RunGate) => boolean,
): Status | null {
  // Matched on the gate's stage (a gate type may sit on several stages); a gate without a stage, on its type and the
  // artefact it decides on.
  const checks = (g: RunGate) =>
    g.stageId !== null
      ? role.stages.some((s) => s.key === g.stageId) || role.gateStages.includes(g.stageId)
      : role.gates.some((r) => r.key === g.type) && g.artifactKey !== null && role.writes.some((w) => w.key === g.artifactKey)
  const waiting = gates.filter((g) => g.status === 'pending' && checks(g))
  if (waiting.length > 0) {
    return engineRunStatus('waiting_on_gate', waiting.some(canAct))
  }
  const working = stages.some((s) => s.state === 'active' && role.stages.some((r) => r.key === s.id))
  return working ? { word: 'Working', style: 'info', pulse: true } : null
}
