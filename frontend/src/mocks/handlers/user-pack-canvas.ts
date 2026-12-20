import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { isRuleEntry, nodeRuleKeys, runsRule, takesRequires, readCanvasDocument, type CanvasDocument, type CanvasNode, type CheckEntry } from '../../engine/canvas/editor/canvas-document'
import { secretNamesIn } from '../../features/pack-builder/tools/tool-model'
import { problem } from './problem'
import { access, record } from './projects'
import type { MockPipeline, MockRule, StoredUserPack } from './user-pack-store'

/**
 * FR-459, FR-460, FR-467 (M92): the mock of `…/pack/pipelines/{key}/validate` and of the pack readiness. A canvas
 * document gets the §4.106 structural checks (CanvasAnalysis: start, unreachable, cycle, dead end, edges) and the
 * pack-reference checks, with the backend's messages; a yaml pipeline has one error when the test lists it as `broken`.
 * FR-513, FR-515, FR-516 (M95): rule entries on a node (`{ rule }` in validators, veto and requires) and Compute and
 * Data source nodes are checked as CanvasAnalysis.Rules does (unknown rule, wrong type, missing rule or output), and a
 * rule node with no inputs of its own reads its rule's required artefacts (CANVAS_INPUT at `data.rule`).
 */

type Diagnostic = Schemas['PipelineDiagnosticDto']

const diag = (code: string, path: string, message: string, nodeId: string | null = null, edgeId: string | null = null): Diagnostic => ({ code, path, message, nodeId, edgeId })

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

/**
 * FR-515, FR-516: the artefacts a rule reads (`inputs: { name: { artifact, optional? } }`): by default the required ones
 * (a rule node's default inputs); with `requiredOnly` false also optional ones and `{ validator_warnings: <artifact> }`
 * (what UserPackUsage counts as used).
 */
export function ruleArtefacts(rule: Pick<MockRule, 'definition'> | undefined, requiredOnly = true): string[] {
  const inputs = isRecord(rule?.definition) && isRecord(rule.definition.inputs) ? Object.values(rule.definition.inputs) : []
  const keys = inputs.flatMap((source) => {
    if (!isRecord(source)) {
      return []
    }
    if (typeof source.artifact === 'string') {
      return requiredOnly && source.optional === true ? [] : [source.artifact]
    }
    return !requiredOnly && typeof source.validator_warnings === 'string' ? [source.validator_warnings] : []
  })
  return [...new Set(keys)]
}

/** As CanvasAnalysis.InputsOf: a node's inputs, or a compute or fetch node's rule's required artefacts when it has none. */
function inputsOf(node: CanvasNode, rules: readonly MockRule[]): { keys: string[]; fromRule: boolean } {
  const own = node.data.inputs ?? []
  if (own.length > 0 || !runsRule(node.type) || !node.data.rule) {
    return { keys: own, fromRule: false }
  }
  return { keys: ruleArtefacts(rules.find((r) => r.key === node.data.rule)), fromRule: true }
}

const ruleTypeWords = {
  compute: "a Compute node runs a 'compute' rule",
  fetch: "a Data source node runs a 'fetch' rule",
  render: "a Render node runs a 'render' rule",
  check: "a validator, veto or requirement names a 'check' rule",
} as const
/** FR-618: what a rule node without its rule is told to choose. */
const ruleChoice = { compute: "the computation ('compute' rule)", fetch: "the data source ('fetch' rule)", render: "the template ('render' rule)" } as const

/** §4.106's structural diagnostics and the user-pack references of one canvas document. */
export function canvasDiagnostics(doc: CanvasDocument, pack: Pick<StoredUserPack, 'agents' | 'artifacts' | 'flows'> & { rules?: MockRule[] }): Diagnostic[] {
  const rules = pack.rules ?? []
  const out: Diagnostic[] = []
  const index = new Map(doc.nodes.map((n, i) => [n.id, i]))
  const byId = new Map(doc.nodes.map((n) => [n.id, n]))
  const at = (id: string) => `nodes[${String(index.get(id) ?? 0)}]`

  doc.nodes.forEach((n, i) => {
    const ref = (field: string, key: string | undefined, list: { key: string }[], noun: string) => {
      if (key && !list.some((c) => c.key === key)) {
        out.push(diag('DEF_USER_PACK_REFERENCE', `nodes[${String(i)}].data.${field}`, `'${key}' isn't one of this pack's ${noun}.`, n.id))
      }
    }
    const rule = (field: string, key: string, type: keyof typeof ruleTypeWords) => {
      const found = rules.find((r) => r.key === key)
      if (!found) {
        out.push(diag('DEF_USER_PACK_REFERENCE', `nodes[${String(i)}].data.${field}`, `'${key}' isn't one of this pack's rules.`, n.id))
      } else if (found.type !== type) {
        out.push(diag('DEF_RULE_INPUT', `nodes[${String(i)}].data.${field}`, `Rule '${key}' is a '${found.type}' rule; ${ruleTypeWords[type]}.`, n.id))
      }
    }
    const checks = (field: 'validators' | 'veto' | 'requires', list: readonly CheckEntry[] | undefined) => {
      ;(list ?? []).forEach((c, k) => {
        if (isRuleEntry(c)) {
          rule(`${field}[${String(k)}].rule`, c.rule, 'check')
        } else {
          ref(`${field}[${String(k)}]`, c, pack.agents, 'agents')
        }
      })
    }
    if (n.type === 'agent') {
      ref('agent', n.data.agent, pack.agents, 'agents')
      ref('output', n.data.output, pack.artifacts, 'artefact templates')
      checks('validators', n.data.validators)
      checks('veto', n.data.veto)
      checks('requires', n.data.requires)
    }
    if (n.type === 'compute' || n.type === 'fetch' || n.type === 'render') {
      if (n.data.rule) {
        rule('rule', n.data.rule, n.type)
      } else {
        out.push(diag('DEF_PARSE', `nodes[${String(i)}].data.rule`, `Choose ${ruleChoice[n.type]} this node runs.`, n.id))
      }
      const json = n.type === 'render' && n.data.rule ? pack.artifacts.find((t) => t.key === n.data.output && t.format === 'json') : undefined
      if (json) {
        // FR-618, as PipelineDefinitionValidator.RuleHandlers: a template writes Markdown or text, not JSON.
        out.push(diag('DEF_RULE_INPUT', `nodes[${String(i)}].data.output`, `Rule '${n.data.rule ?? ''}' writes a Markdown or text document, but stage '${n.id}' outputs '${json.key}', a JSON artifact.`, n.id))
      }
      if (n.data.output) {
        ref('output', n.data.output, pack.artifacts, 'artefact templates')
      } else {
        out.push(diag('DEF_PARSE', `nodes[${String(i)}].data.output`, 'Choose the artefact this node writes.', n.id))
      }
      checks('requires', n.data.requires)
    }
    // As CanvasDocumentReader: check entries a node type doesn't compile are DEF_PARSE (validators and veto on agents
    // only; requires on agent, compute and fetch nodes).
    const notHere = (field: 'validators' | 'veto' | 'requires', applies: boolean) => {
      if (!applies && (n.data[field] ?? []).length > 0) {
        out.push(diag('DEF_PARSE', `nodes[${String(i)}].data.${field}`, `A ${n.type} node has no '${field}'; remove them or move them to an agent node.`, n.id))
      }
    }
    notHere('validators', n.type === 'agent')
    notHere('veto', n.type === 'agent')
    notHere('requires', takesRequires(n.type))
    if (n.type === 'flow') {
      ref('flow', n.data.flow, pack.flows, 'flows')
    }
  })

  const success = doc.edges.filter((e) => e.kind === 'success')
  doc.edges.forEach((e, j) => {
    const source = byId.get(e.source)
    const target = byId.get(e.target)
    const message = !source
      ? `The edge starts at '${e.source}', which isn't a node.`
      : !target
        ? `The edge ends at '${e.target}', which isn't a node.`
        : source.type === 'end'
          ? `'${e.source}' is an end; an end has no outgoing edges.`
          : e.kind === 'reject' && source.type !== 'gate'
            ? `A reject edge goes from a gate; '${e.source}' isn't one.`
            : null
    if (message) {
      out.push(diag('CANVAS_EDGE', `edges[${String(j)}]`, message, null, e.id))
    }
  })

  const nonEnds = doc.nodes.filter((n) => n.type !== 'end')
  const starts = nonEnds.filter((n) => !success.some((e) => e.target === n.id))
  if (doc.nodes.length === 0 || starts.length === 0) {
    out.push(diag('CANVAS_START', 'nodes', 'A pipeline needs a start: a node with no incoming success edge.'))
  } else if (starts.length > 1) {
    const names = starts.map((s) => `'${s.id}'`).join(', ')
    for (const s of starts) {
      out.push(diag('CANVAS_START', at(s.id), `A pipeline has one start (a node with no incoming success edge); ${names} all are.`, s.id))
    }
  }
  const start = starts.length === 1 ? starts[0] : undefined
  if (start) {
    const reached = new Set([start.id])
    const queue = [start.id]
    while (queue.length > 0) {
      const id = queue.shift() ?? ''
      for (const e of success.filter((x) => x.source === id)) {
        if (!reached.has(e.target)) {
          reached.add(e.target)
          queue.push(e.target)
        }
      }
    }
    // As CanvasAnalysis: an end nothing reaches isn't reported (it is simply unused).
    for (const n of nonEnds.filter((x) => !reached.has(x.id))) {
      out.push(diag('CANVAS_UNREACHABLE', at(n.id), `Nothing leads to '${n.id}' from the start ('${start.id}').`, n.id))
    }
  }
  // A success cycle: a node that reaches itself along success edges.
  for (const n of nonEnds) {
    const seen = new Set<string>()
    const stack = success.filter((e) => e.source === n.id).map((e) => e.target)
    while (stack.length > 0) {
      const id = stack.pop() ?? ''
      if (id === n.id) {
        out.push(diag('CANVAS_CYCLE', at(n.id), `Success edges go round from '${n.id}' back to it; loops go through reject or veto edges.`, n.id))
        break
      }
      if (!seen.has(id)) {
        seen.add(id)
        stack.push(...success.filter((e) => e.source === id).map((e) => e.target))
      }
    }
  }
  // CANVAS_INPUT (compute and fetch nodes): an artefact no node before it produces, that isn't an input or project-scoped.
  const reaches = (from: string, to: string) => {
    const seen = new Set<string>()
    const stack = [from]
    while (stack.length > 0) {
      const id = stack.pop() ?? ''
      for (const e of success.filter((x) => x.source === id)) {
        if (e.target === to) {
          return true
        }
        if (!seen.has(e.target)) {
          seen.add(e.target)
          stack.push(e.target)
        }
      }
    }
    return false
  }
  doc.nodes.forEach((n, i) => {
    if (!runsRule(n.type)) {
      return
    }
    const { keys, fromRule } = inputsOf(n, rules)
    keys.forEach((key, k) => {
      const template = pack.artifacts.find((t) => t.key === key)
      if (!template || template.input || template.scope === 'project') {
        return
      }
      if (!doc.nodes.some((m) => m !== n && m.data.output === key && reaches(m.id, n.id))) {
        const field = fromRule ? 'data.rule' : `data.inputs[${String(k)}]`
        out.push(diag('CANVAS_INPUT', `nodes[${String(i)}].${field}`, `No node before '${n.id}' produces '${key}', and it isn't an input (input: true) or a project artefact.`, n.id))
      }
    })
  })
  for (const n of nonEnds.filter((x) => !success.some((e) => e.source === x.id))) {
    out.push(diag('CANVAS_DEAD_END', at(n.id), `'${n.id}' has no success edge; connect it to the next node or an end.`, n.id))
  }
  return out
}

/** A pipeline's diagnostics, optionally for an unsaved `canvas` or `yaml` instead of the saved one. */
export function pipelineDiagnostics(pack: StoredUserPack, p: MockPipeline, unsaved?: { canvas?: unknown; yaml?: unknown }): Diagnostic[] {
  // The posted body decides what is checked (a canvas or YAML), whatever the saved mode; without one, the saved pipeline.
  if (unsaved?.canvas !== undefined && unsaved.canvas !== null) {
    return canvasDiagnostics(readCanvasDocument(unsaved.canvas), pack)
  }
  if (typeof unsaved?.yaml !== 'string' && p.mode === 'canvas') {
    return canvasDiagnostics(readCanvasDocument(p.canvas), pack)
  }
  const yaml = typeof unsaved?.yaml === 'string' ? unsaved.yaml : (p.yaml ?? '')
  if (yaml.trim() === '') {
    return [diag('DEF_PARSE', '$', 'The pipeline has no definition.')]
  }
  return pack.broken.includes(p.key) ? [diag('DEF_REFERENCE', 'stages[0].agent', "Stage 'draft' uses agent 'writer', which the pack doesn't have.")] : []
}

/**
 * Whether a pipeline names component `key` (a yaml word, or a canvas node's settings), as UserPackUsage: a canvas node's
 * agents, artefacts and flow, its rules (FR-513: `{ rule }` entries, a Compute or Data source node's rule) and, with
 * `rules`, the artefacts those rules read.
 */
export function pipelineNames(p: MockPipeline, key: string, rules: readonly MockRule[] = []): boolean {
  if (p.mode === 'canvas') {
    const nodes = readCanvasDocument(p.canvas).nodes
    const named = new Set(nodes.flatMap(nodeRuleKeys))
    const ruleReads = rules.filter((r) => named.has(r.key)).flatMap((r) => ruleArtefacts(r, false))
    return (
      named.has(key) ||
      ruleReads.includes(key) ||
      nodes.some((n) =>
        [n.data.agent, n.data.output, n.data.approves, n.data.flow, n.data.branchOutput, ...(n.data.inputs ?? []), ...(n.data.validators ?? []), ...(n.data.veto ?? []), ...Object.values(n.data.branchOutputs ?? {})].includes(key),
      )
    )
  }
  return p.yaml !== null && new RegExp(`(^|[^a-z0-9_-])${key}($|[^a-z0-9_-])`, 'm').test(p.yaml)
}

/** FR-466: whether a pipeline compiles (a draft snapshot holds only those). */
export const compiles = (pack: StoredUserPack, p: MockPipeline) => pipelineDiagnostics(pack, p).length === 0

const hostOf = (url: string) => /^https:\/\/([^/?#:]+)/i.exec(url)?.[1]?.toLowerCase() ?? ''

/** FR-467, as UserPackReadiness: per-pipeline counts, unused components, missing secrets, unconfirmed hosts. */
export function packReadiness(pack: StoredUserPack): Schemas['UserPackReadinessDto'] {
  const pipelines = pack.pipelines.map((p) => ({ key: p.key, title: p.title, mode: p.mode, errors: pipelineDiagnostics(pack, p).length, warnings: 0 }))
  const used = (key: string) => pack.pipelines.some((p) => pipelineNames(p, key, pack.rules))
  const usedFlows = pack.flows.filter((f) => used(f.key))
  const flowNames = (key: string) => usedFlows.some((f) => JSON.stringify(f.config).includes(`"${key}"`))
  const usedAgents = pack.agents.filter((a) => used(a.key) || flowNames(a.key))
  const unusedComponents = [
    ...pack.agents.filter((a) => !usedAgents.includes(a)).map((a) => ({ kind: 'agent', key: a.key })),
    ...pack.artifacts.filter((t) => !used(t.key)).map((t) => ({ kind: 'artifact', key: t.key })),
    ...pack.tools.filter((t) => !usedAgents.some((a) => a.tools.includes(t.key))).map((t) => ({ kind: 'tool', key: t.key })),
    ...pack.flows.filter((f) => !usedFlows.includes(f)).map((f) => ({ kind: 'flow', key: f.key })),
  ]
  const hostsBySecret = new Map<string, Set<string>>()
  for (const tool of pack.tools) {
    for (const name of secretNamesIn(Object.values(tool.headers))) {
      hostsBySecret.set(name, (hostsBySecret.get(name) ?? new Set<string>()).add(hostOf(tool.url)))
    }
  }
  const names = [...hostsBySecret.keys()].sort()
  const missingSecrets = names.filter((n) => !pack.secrets.find((s) => s.name === n)?.hasValue)
  const unconfirmedSecretHosts = names.flatMap((name) => {
    const secret = pack.secrets.find((s) => s.name === name)
    if (!secret?.hasValue) {
      return []
    }
    const hosts = [...(hostsBySecret.get(name) ?? [])].filter((h) => h !== '' && !secret.confirmedHosts.includes(h)).sort()
    return hosts.length > 0 ? [{ name, hosts }] : []
  })
  const canRun = pipelines.some((p) => p.errors === 0)
  return {
    pipelines,
    unusedComponents,
    missingSecrets,
    unconfirmedSecretHosts,
    // FR-514: user-packs.ts adds the rules (withRules).
    rules: [],
    canRun,
    canPublish: canRun && pipelines.every((p) => p.errors === 0) && missingSecrets.length === 0,
  }
}

/** FR-460: `POST …/pack/pipelines/{key}/validate` (Viewer and up), for the saved pipeline or an unsaved body. */
export function validateHandler(packOf: (projectId: string) => StoredUserPack | undefined) {
  return http.post('*/api/engine-projects/:id/pack/pipelines/:key/validate', async ({ request, params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    const pack = packOf(a.project.id)
    if (!pack) {
      return problem(409, 'PROJECT_KIND_MISMATCH', 'This project has no pack of its own.')
    }
    const pipeline = pack.pipelines.find((p) => p.key === params.key)
    if (!pipeline) {
      return problem(404, 'NOT_FOUND', 'The component was not found.')
    }
    const body = ((await record(request)) as Record<string, unknown> | null) ?? {}
    const unsaved = { canvas: body.canvas ?? undefined, yaml: body.yaml ?? undefined }
    return HttpResponse.json<Diagnostic[]>(pipelineDiagnostics(pack, pipeline, unsaved))
  })
}
