/**
 * FR-458, §4.105: a communication flow's settings per kind, read from and written to the API's `config` object (the
 * shapes `UserPackFlows.Parse` reads), and the "who speaks to whom" graph the Flows page draws. Pure; the API checks
 * the settings again and names the field of any problem (`config.participants[1].role`).
 */
import type { FlowKind } from '../pack-api'

export interface Participant {
  agent: string
  role: string
}
export interface DebateBranch {
  name: string
  agents: string[]
}

export interface FlowSettings {
  /** conversation */
  participants: Participant[]
  opener: string
  maxTurns: number
  stopPhrase: string
  /** debate */
  branches: DebateBranch[]
  /** ensemble (`agents`), map and variants (`agent`) */
  agents: string[]
  aggregator: string
  agent: string
  over: string
  reducer: string
  maxItems: number
  maxParallel: number
  count: number
  /** variants: `''` means a person picks at a gate */
  selectAgent: string
}

export const flowKindLabels: Record<FlowKind, string> = {
  conversation: 'Conversation',
  debate: 'Debate',
  ensemble: 'Ensemble',
  map: 'Map',
  variants: 'Variants',
}

export const flowKindHelp: Record<FlowKind, string> = {
  conversation: 'Agents take turns in roles until a stop phrase or the turn limit.',
  debate: 'Two or more sides work in parallel, then their results are joined.',
  ensemble: 'Several agents answer in isolation; an aggregating agent combines them.',
  map: 'One agent handles each item of a list; a reducing agent may combine the results.',
  variants: 'An agent writes several drafts; a person or an agent picks one.',
}

/** §4.105 and the engine's construct limits (UserPackFlows). */
export const flowLimits = { participants: [2, 6], maxTurns: 40, defaultTurns: 20, branches: [2, 5], ensemble: [2, 10], maxItems: 200, maxParallel: 8, variants: [2, 5] } as const

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const text = (v: unknown) => (typeof v === 'string' ? v : '')
const int = (v: unknown, fallback: number) => (typeof v === 'number' && Number.isInteger(v) ? v : fallback)
const strings = (v: unknown) => (Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string') : [])

export const emptySettings = (): FlowSettings => ({
  participants: [
    { agent: '', role: '' },
    { agent: '', role: '' },
  ],
  opener: '',
  maxTurns: flowLimits.defaultTurns,
  stopPhrase: '',
  branches: [
    { name: '', agents: [] },
    { name: '', agents: [] },
  ],
  agents: [],
  aggregator: '',
  agent: '',
  over: '',
  reducer: '',
  maxItems: flowLimits.maxItems,
  maxParallel: flowLimits.maxParallel,
  count: 3,
  selectAgent: '',
})

/** The settings form's values from a stored `config` (unknown keys and wrong types fall back to the defaults). */
export function settingsOf(kind: FlowKind, config: unknown): FlowSettings {
  const s = emptySettings()
  const c = isRecord(config) ? config : {}
  switch (kind) {
    case 'conversation': {
      const list = Array.isArray(c.participants) ? c.participants.filter(isRecord) : []
      if (list.length > 0) {
        s.participants = list.map((p) => ({ agent: text(p.agent), role: text(p.role) }))
      }
      s.opener = text(c.opener)
      s.maxTurns = int(c.max_turns, flowLimits.defaultTurns)
      s.stopPhrase = isRecord(c.stop) ? text(c.stop.phrase) : ''
      break
    }
    case 'debate': {
      const list = Array.isArray(c.branches) ? c.branches.filter(isRecord) : []
      if (list.length > 0) {
        s.branches = list.map((b) => ({ name: text(b.name), agents: strings(b.agents) }))
      }
      break
    }
    case 'ensemble':
      s.agents = strings(c.agents)
      s.aggregator = text(c.aggregator)
      break
    case 'map':
      s.agent = text(c.agent)
      s.over = text(c.over)
      s.reducer = text(c.reducer)
      s.maxItems = int(c.max_items, flowLimits.maxItems)
      s.maxParallel = int(c.max_parallel, flowLimits.maxParallel)
      break
    case 'variants':
      s.agent = text(c.agent)
      s.count = int(c.count, 3)
      s.selectAgent = isRecord(c.select) ? text(c.select.agent) : ''
      break
  }
  return s
}

/** The `config` object the API stores for `kind`. */
export function configOf(kind: FlowKind, s: FlowSettings): Record<string, unknown> {
  switch (kind) {
    case 'conversation':
      return {
        participants: s.participants.map((p) => ({ agent: p.agent, role: p.role.trim() })),
        opener: s.opener,
        max_turns: s.maxTurns,
        ...(s.stopPhrase.trim() !== '' ? { stop: { phrase: s.stopPhrase.trim() } } : {}),
      }
    case 'debate':
      return { branches: s.branches.map((b) => ({ name: b.name.trim(), agents: b.agents })) }
    case 'ensemble':
      return { agents: s.agents, aggregator: s.aggregator }
    case 'map':
      return {
        agent: s.agent,
        over: s.over.trim(),
        ...(s.reducer !== '' ? { reducer: s.reducer } : {}),
        max_items: s.maxItems,
        max_parallel: s.maxParallel,
      }
    case 'variants':
      return { agent: s.agent, count: s.count, select: s.selectAgent === '' ? 'gate' : { agent: s.selectAgent } }
  }
}

/** The pack agents a flow names, in order, each once. */
export function agentsOf(kind: FlowKind, s: FlowSettings): string[] {
  const all =
    kind === 'conversation'
      ? s.participants.map((p) => p.agent)
      : kind === 'debate'
        ? s.branches.flatMap((b) => b.agents)
        : kind === 'ensemble'
          ? [...s.agents, s.aggregator]
          : kind === 'map'
            ? [s.agent, s.reducer]
            : [s.agent, s.selectAgent]
  return [...new Set(all.filter((a) => a !== ''))]
}

/** One arrow of the diagram: `from` speaks to (or hands its work to) `to`. */
export interface FlowEdge {
  from: string
  to: string
}

/** The diagram: node labels in columns (left to right) and the arrows between them. */
export interface FlowGraph {
  columns: string[][]
  edges: FlowEdge[]
}

const or = (name: string, fallback: string) => (name === '' ? fallback : name)

/** FR-458: who speaks to whom, for the Flows page's diagram and its text list. */
export function flowGraph(kind: FlowKind, s: FlowSettings): FlowGraph {
  switch (kind) {
    case 'conversation': {
      const names = s.participants.map((p, i) => `${or(p.agent, `Agent ${String(i + 1)}`)}${p.role ? ` (${p.role})` : ''}`)
      const first = Math.max(0, s.participants.findIndex((p) => p.role !== '' && p.role === s.opener))
      const order = [...names.slice(first), ...names.slice(0, first)]
      const edges = order.map((from, i) => ({ from, to: order[(i + 1) % order.length] ?? from })).filter((e) => e.from !== e.to)
      return { columns: order.map((n) => [n]), edges }
    }
    case 'debate': {
      const join = 'Join'
      const sides = s.branches.map((b, i) => b.agents.map((a) => `${a} · ${or(b.name, `Side ${String(i + 1)}`)}`))
      const depth = Math.max(1, ...sides.map((x) => x.length))
      const columns = Array.from({ length: depth }, (_, d) => sides.map((x) => x[d]).filter((n): n is string => n !== undefined))
      const edges: FlowEdge[] = sides.flatMap((x) => [...x.slice(1).map((to, i) => ({ from: x[i] ?? '', to })), ...(x.length > 0 ? [{ from: x[x.length - 1] ?? '', to: join }] : [])])
      return { columns: [...columns, [join]], edges }
    }
    case 'ensemble': {
      const input = 'Input'
      const aggregator = or(s.aggregator, 'Aggregator')
      return {
        columns: [[input], s.agents, [aggregator]],
        edges: [...s.agents.map((a) => ({ from: input, to: a })), ...s.agents.map((a) => ({ from: a, to: aggregator }))],
      }
    }
    case 'map': {
      const items = `Each item of ${or(s.over, 'the input')}`
      const agent = or(s.agent, 'Agent')
      return {
        columns: [[items], [agent], ...(s.reducer ? [[s.reducer]] : [])],
        edges: [{ from: items, to: agent }, ...(s.reducer ? [{ from: agent, to: s.reducer }] : [])],
      }
    }
    case 'variants': {
      const drafts = Array.from({ length: Math.max(1, s.count) }, (_, i) => `${or(s.agent, 'Agent')} · draft ${String(i + 1)}`)
      const picker = s.selectAgent === '' ? 'A person picks (gate)' : `${s.selectAgent} picks`
      return { columns: [drafts, [picker]], edges: drafts.map((d) => ({ from: d, to: picker })) }
    }
  }
}
