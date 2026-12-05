import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { readCanvasDocument, type CanvasDocument } from '../../engine/canvas/editor/canvas-document'
import { secretNamesIn } from '../../features/pack-builder/tools/tool-model'
import { problem } from './problem'
import { access, record } from './projects'
import type { MockPipeline, StoredUserPack } from './user-pack-store'

/**
 * FR-459, FR-460, FR-467 (M92): the mock of `…/pack/pipelines/{key}/validate` and of the pack readiness. A canvas
 * document gets the §4.106 structural checks (CanvasAnalysis: start, unreachable, cycle, dead end, edges) and the
 * pack-reference checks, with the backend's messages; a yaml pipeline has one error when the test lists it as `broken`.
 */

type Diagnostic = Schemas['PipelineDiagnosticDto']

const diag = (code: string, path: string, message: string, nodeId: string | null = null, edgeId: string | null = null): Diagnostic => ({ code, path, message, nodeId, edgeId })

/** §4.106's structural diagnostics and the user-pack references of one canvas document. */
export function canvasDiagnostics(doc: CanvasDocument, pack: Pick<StoredUserPack, 'agents' | 'artifacts' | 'flows'>): Diagnostic[] {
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
    if (n.type === 'agent') {
      ref('agent', n.data.agent, pack.agents, 'agents')
      ref('output', n.data.output, pack.artifacts, 'artefact templates')
    }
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

/** Whether a pipeline names component `key` (a yaml word, or a canvas node's settings). */
export function pipelineNames(p: MockPipeline, key: string): boolean {
  if (p.mode === 'canvas') {
    return readCanvasDocument(p.canvas).nodes.some((n) =>
      [n.data.agent, n.data.output, n.data.approves, n.data.flow, n.data.branchOutput, ...(n.data.inputs ?? []), ...(n.data.validators ?? []), ...(n.data.veto ?? []), ...Object.values(n.data.branchOutputs ?? {})].includes(key),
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
  const used = (key: string) => pack.pipelines.some((p) => pipelineNames(p, key))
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
