import type { Schemas } from '../../../api/client'

/**
 * FR-459, FR-461, §4.106: a canvas pipeline document as the API stores it (`{ nodes, edges }`; the contract types it as
 * free JSON, so it is read defensively here). Pure: reading, writing, defaults and the text both the outline and the
 * canvas show for a node or an edge.
 */

export type CanvasNodeType = 'agent' | 'gate' | 'flow' | 'compute' | 'fetch' | 'render' | 'end'
export type CanvasEdgeKind = 'success' | 'reject' | 'veto'
export type ToolPolicy = 'read' | 'write' | 'destructive'
export type ApprovalMode = 'strict' | 'advisory' | 'autonomous'
export type InvalidThen = 'escalate' | 'fail'
export type EndStatus = 'completed' | 'failed'

export const nodeTypes: readonly CanvasNodeType[] = ['agent', 'gate', 'flow', 'compute', 'fetch', 'render', 'end']
export const edgeKinds: readonly CanvasEdgeKind[] = ['success', 'reject', 'veto']
export const toolPolicies: readonly ToolPolicy[] = ['read', 'write', 'destructive']
export const approvalModes: readonly ApprovalMode[] = ['strict', 'advisory', 'autonomous']

/**
 * FR-513 (M95, D-1.0.0-57): a check rule named on a node, `{ rule: <key> }`. Other keys in the object are ignored by the
 * API, so the editor keeps any it reads, unchanged.
 */
export interface RuleEntry {
  rule: string
  [key: string]: unknown
}
/** FR-461, FR-513: a `validators` or `veto` entry: an agent's key, or a check rule. */
export type CheckEntry = string | RuleEntry

/** §4.106: the settings of a node; which apply depends on its type (the API ignores the rest). */
export interface CanvasNodeData {
  title?: string
  agent?: string
  inputs?: string[]
  output?: string
  validators?: CheckEntry[]
  onInvalid?: { retry: number; then: InvalidThen }
  veto?: CheckEntry[]
  /** FR-513: check rules that must find nothing before the stage starts (agent, compute, fetch and render nodes). */
  requires?: RuleEntry[]
  /** FR-515, FR-516, FR-618: a compute, fetch or render node's rule key. */
  rule?: string
  toolPolicy?: ToolPolicy
  gateType?: string
  approves?: string
  modes?: ApprovalMode[]
  description?: string
  flow?: string
  branchOutput?: string
  branchOutputs?: Record<string, string>
  status?: EndStatus
}

export interface CanvasNode {
  id: string
  type: CanvasNodeType
  position: { x: number; y: number }
  data: CanvasNodeData
  /** Data keys the editor doesn't know or can't read, saved back unchanged. */
  extra?: Record<string, unknown>
  /** Node keys other than id, type, position and data, saved back unchanged. */
  rest?: Record<string, unknown>
}

export interface CanvasEdge {
  id: string
  source: string
  target: string
  kind: CanvasEdgeKind
  maxIterations?: number
  /** Keys the editor doesn't know or can't read, saved back unchanged. */
  extra?: Record<string, unknown>
}

export interface CanvasDocument {
  nodes: CanvasNode[]
  edges: CanvasEdge[]
  /** Nodes and edges the editor can't read (an unknown type or kind): not drawn, saved back unchanged. */
  kept?: { nodes: unknown[]; edges: unknown[] }
}

/** The document as saved: the readable nodes and edges, then the kept ones as they were. */
export interface WrittenDocument {
  nodes: unknown[]
  edges: unknown[]
}

/** FR-460: one diagnostic from `…/validate`. */
export type CanvasDiagnostic = Schemas['PipelineDiagnosticDto']

export const emptyDocument = (): CanvasDocument => ({ nodes: [], edges: [] })

/** §4.106: a node id is a stage id. */
export const nodeIdPattern = /^[a-z][a-z0-9_]{1,39}$/

export const nodeTypeLabels: Record<CanvasNodeType, string> = { agent: 'Agent', gate: 'Gate', flow: 'Flow', compute: 'Compute', fetch: 'Data source', render: 'Render', end: 'End' }
export const edgeKindLabels: Record<CanvasEdgeKind, string> = { success: 'success', reject: 'reject', veto: 'veto' }

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const str = (v: unknown) => (typeof v === 'string' ? v : undefined)
const oneOf = <T extends string>(v: unknown, values: readonly T[]) => (values as readonly unknown[]).includes(v) ? (v as T) : undefined

const allStrings = (v: unknown): string[] | undefined => (Array.isArray(v) && v.every((x) => typeof x === 'string') ? v : undefined)

/** Whether `v` is a `{ rule: <key> }` entry (FR-513). */
export const isRuleEntry = (v: unknown): v is RuleEntry => isRecord(v) && typeof v.rule === 'string'

/**
 * FR-513: a `validators`/`veto` list (agent keys and `{ rule }` objects) or, with `agents` false, a `requires` list
 * (`{ rule }` only), read whole: a list with any other entry isn't read (it is saved back as it was, and the API reports
 * it as `DEF_PARSE`).
 */
const checkList =
  (agents: boolean) =>
  (v: unknown): CheckEntry[] | undefined =>
    Array.isArray(v) && v.every((x) => (agents && typeof x === 'string') || isRuleEntry(x)) ? (v as CheckEntry[]) : undefined

/** The agent keys of a check list, in order. */
export const checkAgents = (list: readonly CheckEntry[] | undefined): string[] => (list ?? []).filter((c): c is string => typeof c === 'string')
/** The rule keys of a check list, in order. */
export const checkRules = (list: readonly CheckEntry[] | undefined): string[] => (list ?? []).filter(isRuleEntry).map((c) => c.rule)

/**
 * FR-513: a check list with its agents (or its rules) set to `keys`: the other kind and the entries still chosen stay
 * where they are (an entry's extra keys too), and new ones go at the end, so the node's order (the compiled order) holds.
 */
export function withChecks<T extends CheckEntry>(list: readonly T[] | undefined, kind: 'agent' | 'rule', keys: readonly string[]): T[] {
  const keyOf = (c: CheckEntry) => (typeof c === 'string' ? c : c.rule)
  const mine = (c: CheckEntry) => (kind === 'agent' ? typeof c === 'string' : isRuleEntry(c))
  const kept = (list ?? []).filter((c) => !mine(c) || keys.includes(keyOf(c)))
  const added = keys.filter((k) => !kept.some((c) => mine(c) && keyOf(c) === k)).map((k) => (kind === 'agent' ? k : { rule: k }) as T)
  return [...kept, ...added]
}

/** FR-515, FR-516, FR-618: the nodes that run a rule as their stage (Compute, Data source, Render). */
export const runsRule = (type: CanvasNodeType) => type === 'compute' || type === 'fetch' || type === 'render'
/** Whether a node's `requires` compiles (agent and rule nodes); `validators` and `veto` compile on agents only. */
export const takesRequires = (type: CanvasNodeType) => type === 'agent' || runsRule(type)

/**
 * FR-513: the check rules a node names that the compiler emits: `requires` on agent, compute and fetch nodes, then
 * `validators` and `veto` on an agent. Entries elsewhere aren't compiled (the API reports them as `DEF_PARSE`).
 */
export function nodeCheckRules(node: Pick<CanvasNode, 'type' | 'data'>): { requires: string[]; validators: string[]; veto: string[] } {
  const d = node.data
  const agent = node.type === 'agent'
  return { requires: takesRequires(node.type) ? checkRules(d.requires) : [], validators: agent ? checkRules(d.validators) : [], veto: agent ? checkRules(d.veto) : [] }
}

/** Every rule key a node names (as UserPackUsage): its compiled check rules, then a compute or fetch node's rule. */
export function nodeRuleKeys(node: Pick<CanvasNode, 'type' | 'data'>): string[] {
  const c = nodeCheckRules(node)
  const own = runsRule(node.type) && node.data.rule ? [node.data.rule] : []
  return [...c.requires, ...c.validators, ...c.veto, ...own]
}

/** Each known key read whole (a value of the wrong shape isn't read); what isn't read goes to `extra`, unchanged. */
function readData(raw: unknown): { data: CanvasNodeData; extra: Record<string, unknown> } {
  if (!isRecord(raw)) {
    return { data: {}, extra: {} }
  }
  const readers: Record<keyof CanvasNodeData, (v: unknown) => unknown> = {
    title: str,
    agent: str,
    inputs: allStrings,
    output: str,
    validators: checkList(true),
    onInvalid: (v) =>
      isRecord(v) && typeof v.retry === 'number' && Number.isInteger(v.retry) && oneOf(v.then ?? 'escalate', ['escalate', 'fail'] as const) && Object.keys(v).every((k) => k === 'retry' || k === 'then')
        ? { retry: v.retry, then: oneOf(v.then ?? 'escalate', ['escalate', 'fail'] as const) }
        : undefined,
    veto: checkList(true),
    requires: checkList(false),
    rule: str,
    toolPolicy: (v) => oneOf(v, toolPolicies),
    gateType: str,
    approves: str,
    modes: (v) => (allStrings(v)?.every((m) => oneOf(m, approvalModes)) ? v : undefined),
    description: str,
    flow: str,
    branchOutput: str,
    branchOutputs: (v) => (isRecord(v) && Object.values(v).every((x) => typeof x === 'string') ? v : undefined),
    status: (v) => oneOf(v, ['completed', 'failed'] as const),
  }
  const data: Record<string, unknown> = {}
  const extra: Record<string, unknown> = {}
  for (const [key, value] of Object.entries(raw)) {
    const reader = (readers as Record<string, ((v: unknown) => unknown) | undefined>)[key]
    const read = reader ? reader(value) : undefined
    if (read === undefined) {
      extra[key] = value
    } else {
      data[key] = read
    }
  }
  return { data, extra }
}

/**
 * The stored document (a pipeline DTO's `canvas`), read leniently: a node or edge the editor can't read is kept aside
 * and saved back unchanged, as are unknown keys (the API reports what's wrong as `DEF_PARSE` when validating).
 */
export function readCanvasDocument(raw: unknown): CanvasDocument {
  if (!isRecord(raw)) {
    return emptyDocument()
  }
  const kept = { nodes: [] as unknown[], edges: [] as unknown[] }
  const nodes: CanvasNode[] = (Array.isArray(raw.nodes) ? raw.nodes : []).flatMap((n): CanvasNode[] => {
    const type = isRecord(n) ? oneOf(n.type, nodeTypes) : undefined
    const position = isRecord(n) && isRecord(n.position) && typeof n.position.x === 'number' && typeof n.position.y === 'number' ? { x: n.position.x, y: n.position.y } : null
    if (!isRecord(n) || typeof n.id !== 'string' || !type || !position || (n.data !== undefined && !isRecord(n.data))) {
      kept.nodes.push(n)
      return []
    }
    const { data, extra } = readData(n.data)
    const rest = Object.fromEntries(Object.entries(n).filter(([k]) => !['id', 'type', 'position', 'data'].includes(k)))
    return [{ id: n.id, type, position, data, ...(Object.keys(extra).length > 0 ? { extra } : {}), ...(Object.keys(rest).length > 0 ? { rest } : {}) }]
  })
  const edges: CanvasEdge[] = (Array.isArray(raw.edges) ? raw.edges : []).flatMap((e): CanvasEdge[] => {
    const kind = isRecord(e) ? (e.kind === undefined ? 'success' : oneOf(e.kind, edgeKinds)) : undefined
    if (!isRecord(e) || typeof e.id !== 'string' || typeof e.source !== 'string' || typeof e.target !== 'string' || !kind) {
      kept.edges.push(e)
      return []
    }
    const edge: CanvasEdge = { id: e.id, source: e.source, target: e.target, kind }
    const extra = Object.fromEntries(Object.entries(e).filter(([k]) => !['id', 'source', 'target', 'kind', 'maxIterations'].includes(k)))
    if (typeof e.maxIterations === 'number' && Number.isInteger(e.maxIterations)) {
      edge.maxIterations = e.maxIterations
    } else if (e.maxIterations !== undefined) {
      extra.maxIterations = e.maxIterations
    }
    if (Object.keys(extra).length > 0) {
      edge.extra = extra
    }
    return [edge]
  })
  return kept.nodes.length > 0 || kept.edges.length > 0 ? { nodes, edges, kept } : { nodes, edges }
}

/** A position as a plain decimal: the API's stored JSON refuses exponents and `-0`, so positions are whole numbers. */
export const plainNumber = (n: number) => {
  const rounded = Math.round(Number.isFinite(n) ? n : 0)
  return Object.is(rounded, -0) ? 0 : Math.max(-1_000_000, Math.min(1_000_000, rounded))
}

/** The node's settings without empty strings (§4.106), after the keys kept unread (both saved back as read). */
function writeData(data: CanvasNodeData, extra: Record<string, unknown> = {}): CanvasNodeData {
  const out: Record<string, unknown> = { ...extra }
  for (const [key, value] of Object.entries(data) as [keyof CanvasNodeData, unknown][]) {
    if (value === undefined || (typeof value === 'string' && value.trim() === '')) {
      continue
    }
    out[key] = key === 'onInvalid' && data.onInvalid ? { retry: Math.round(data.onInvalid.retry), then: data.onInvalid.then } : value
  }
  return out
}

/** The document as it is saved and validated: whole-number positions, each node's own fields, and what was kept. */
export function writeCanvasDocument(doc: CanvasDocument): WrittenDocument {
  return {
    nodes: [
      ...doc.nodes.map((n) => ({ ...n.rest, id: n.id, type: n.type, position: { x: plainNumber(n.position.x), y: plainNumber(n.position.y) }, data: writeData(n.data, n.extra) })),
      ...(doc.kept?.nodes ?? []),
    ],
    edges: [
      ...doc.edges.map((e) => ({ ...e.extra, id: e.id, source: e.source, target: e.target, kind: e.kind, ...(e.maxIterations !== undefined ? { maxIterations: e.maxIterations } : {}) })),
      ...(doc.kept?.edges ?? []),
    ],
  }
}

/** A new node's settings (§4.106 defaults), with a palette item's preset on top. */
export function defaultData(type: CanvasNodeType, preset: CanvasNodeData = {}): CanvasNodeData {
  const base: Record<CanvasNodeType, CanvasNodeData> = {
    agent: { agent: '', inputs: [], output: '', validators: [], veto: [], toolPolicy: 'read' },
    gate: { gateType: 'approval', approves: '', modes: ['strict'], description: '' },
    flow: { flow: '', inputs: [], output: '' },
    compute: { rule: '', inputs: [], output: '' },
    fetch: { rule: '', inputs: [], output: '' },
    render: { rule: '', inputs: [], output: '' },
    end: { status: 'completed' },
  }
  return { ...base[type], ...preset }
}

/** A fresh node id: `agent_1`, `gate_2`…; an end is named after its status (`done`, `failed`) when that is free. */
export function nextNodeId(doc: CanvasDocument, type: CanvasNodeType, data: CanvasNodeData = {}): string {
  const taken = new Set(doc.nodes.map((n) => n.id))
  if (type === 'end') {
    const name = data.status === 'failed' ? 'failed' : 'done'
    if (!taken.has(name)) {
      return name
    }
  }
  const stem = type === 'end' ? 'end' : type
  let i = 1
  while (taken.has(`${stem}_${String(i)}`)) {
    i += 1
  }
  return `${stem}_${String(i)}`
}

/** A fresh edge id (`e_<source>_<target>`, numbered when taken). */
export function nextEdgeId(doc: CanvasDocument, source: string, target: string): string {
  const taken = new Set(doc.edges.map((e) => e.id))
  const stem = `e_${source}_${target}`
  if (!taken.has(stem)) {
    return stem
  }
  let i = 2
  while (taken.has(`${stem}_${String(i)}`)) {
    i += 1
  }
  return `${stem}_${String(i)}`
}

/** A node's title: its own, else its id in words ("review_post" → "Review post"). */
export function nodeTitle(node: CanvasNode): string {
  if (node.data.title?.trim()) {
    return node.data.title.trim()
  }
  const words = node.id.replace(/_+/g, ' ').trim()
  return words.charAt(0).toUpperCase() + words.slice(1)
}

/** What a node is about, after its type: "agent writer", "gate post_approval", "completed"… */
export function nodeDetail(node: CanvasNode): string | null {
  switch (node.type) {
    case 'agent':
      return node.data.agent ? `agent ${node.data.agent}` : 'no agent chosen'
    case 'gate':
      return node.data.approves ? `approves ${node.data.approves}` : 'approves nothing yet'
    case 'flow':
      return node.data.flow ? `flow ${node.data.flow}` : 'no flow chosen'
    case 'compute':
      return node.data.rule ? `compute rule ${node.data.rule}` : 'no compute rule chosen'
    case 'fetch':
      return node.data.rule ? `data source rule ${node.data.rule}` : 'no data source rule chosen'
    case 'render':
      return node.data.rule ? `template rule ${node.data.rule}` : 'no template rule chosen'
    case 'end':
      return node.data.status === 'failed' ? 'run fails' : 'run completes'
  }
}

/**
 * FR-513: the check rules a node names, as text: "requires rule a, validated by rule b, veto rule c" (empty when none).
 */
export function nodeRulesText(node: CanvasNode): string | null {
  const c = nodeCheckRules(node)
  const part = (words: string, keys: string[]) => (keys.length > 0 ? `${words} ${keys.length === 1 ? 'rule' : 'rules'} ${keys.join(', ')}` : null)
  const parts = [part('requires', c.requires), part('validated by', c.validators), part('veto', c.veto)].filter(Boolean)
  return parts.length > 0 ? parts.join(', ') : null
}

/** A node as one line of text: "Draft, Agent node, agent writer" (then the check rules it names). */
export function nodeText(node: CanvasNode): string {
  return [nodeTitle(node), `${nodeTypeLabels[node.type]} node`, nodeDetail(node), nodeRulesText(node)].filter(Boolean).join(', ')
}

/** An edge as one line of text: "Draft to Review, success" (with a reject edge's cap). */
export function edgeText(doc: CanvasDocument, edge: CanvasEdge): string {
  const title = (id: string) => {
    const node = doc.nodes.find((n) => n.id === id)
    return node ? nodeTitle(node) : id
  }
  const cap = edge.kind === 'reject' && edge.maxIterations !== undefined ? `, up to ${String(edge.maxIterations)} times` : ''
  return `${title(edge.source)} to ${title(edge.target)}, ${edgeKindLabels[edge.kind]}${cap}`
}

/** The diagnostics about one node or one edge. */
export const diagnosticsFor = (diagnostics: readonly CanvasDiagnostic[], target: { nodeId?: string; edgeId?: string }) =>
  diagnostics.filter((d) => (target.nodeId !== undefined && d.nodeId === target.nodeId) || (target.edgeId !== undefined && d.edgeId === target.edgeId))

export const problemCount = (n: number) => (n === 1 ? '1 problem' : `${String(n)} problems`)

/** The drag payload of a palette item (FR-461: drag a node onto the canvas). */
export const PALETTE_MIME = 'application/x-tevrin-canvas-node'
export interface PalettePayload {
  nodeType: CanvasNodeType
  preset?: CanvasNodeData
}
