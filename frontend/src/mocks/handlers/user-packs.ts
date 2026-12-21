import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { minimumTier, secretNamesIn, tierAllowed, toolMethods, urlProblem } from '../../features/pack-builder/tools/tool-model'
import { antiforgeryFailure } from './auth'
import { intakeDefinition } from './engine-run-control'
import { problem } from './problem'
import { ensureCopy } from './user-pack-copies'
import { agentLlm } from './project-llm'
import { access, record, type Access } from './projects'
import { compiles, packReadiness, pipelineDiagnostics, pipelineNames, validateHandler } from './user-pack-canvas'
import { checkRuleBody, readRuleFile, ruleDiagnostics, rulesBlockingRun, rulesReadiness } from './user-pack-rule-model'
import {
  nextVersion,
  packOfProject,
  userPacksDb,
  type MockAgent,
  type MockFlow,
  type MockPipeline,
  type MockRule,
  type MockTemplate,
  type MockTool,
  type MockZip,
  type StoredUserPack,
} from './user-pack-store'

/**
 * FR-452–FR-466 (1.0.0 PR 3): the user pack API as the backend answers it (UserPackEndpoints, UserPackTransferEndpoints),
 * the draft pipelines read through a project, and PACK_INVALID on a draft run. Viewers read; Contributors and up write.
 */

type Kind = 'agents' | 'artifacts' | 'tools' | 'rules' | 'flows' | 'pipelines'
type Component = MockAgent | MockTemplate | MockTool | MockRule | MockFlow | MockPipeline
type Granted = Exclude<Access, Response>

const limits: Record<Kind, number> = { agents: 30, artifacts: 50, tools: 20, rules: 60, flows: 20, pipelines: 5 }
const refKinds: Record<Kind, string> = { agents: 'agent', artifacts: 'artifact', tools: 'tool', rules: 'rule', flows: 'flow', pipelines: 'pipeline' }
const keyPattern = (kind: Kind) => (kind === 'artifacts' ? /^[a-z][a-z0-9_]{1,39}$/ : /^[a-z][a-z0-9-]{1,39}$/)
const validJsonTypes = new Set(['object', 'array', 'string', 'number', 'integer', 'boolean', 'null'])

export const validation = (errors: Record<string, string[]>) => problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors })
const stale = () => problem(409, 'CONFLICT', 'Someone else changed this first. Reload and try again.')
const notFound = () => problem(404, 'NOT_FOUND', 'The component was not found.')

/** The project's pack, with the caller's access (writers only for `write`). */
export function packAccess(id: unknown, request: Request, write: boolean): { a: Granted; pack: StoredUserPack } | Response {
  const a = access(id)
  if (a instanceof Response) {
    return a
  }
  if (write) {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    if (a.level === 'viewer') {
      return problem(403, 'FORBIDDEN', 'Contributors and Owners edit the pack.')
    }
  }
  const pack = packOfProject(a.project.id)
  if (!pack) {
    return problem(409, 'PROJECT_KIND_MISMATCH', 'This project has no pack of its own.')
  }
  // FR-624: the first write on an official pack's project makes its copy (or is refused with PACK_INVALID).
  const refused = write ? ensureCopy(a, pack) : null
  return refused ?? { a, pack }
}

/** A schema the engine refuses (a `type` that isn't a JSON type), as UserPackCompiler.SchemaProblem would. */
function schemaProblem(schema: unknown): string | null {
  if (typeof schema !== 'object' || schema === null) {
    return null
  }
  const type = (schema as { type?: unknown }).type
  return type !== undefined && !(typeof type === 'string' && validJsonTypes.has(type)) ? `'${JSON.stringify(type)}' is not a JSON Schema type.` : null
}

/** FR-455, §4.107: a tool's fields, as UserPackComponentChecks.Tool checks them (first problem per field). */
function checkTool(body: Record<string, unknown>): Record<string, string[]> {
  const errors: Record<string, string[]> = {}
  const method = typeof body.method === 'string' ? body.method.toUpperCase() : ''
  if (typeof body.description !== 'string' || body.description.trim() === '') {
    errors.description = ['A description is required: it is what the model reads.']
  }
  if (!(toolMethods as readonly string[]).includes(method)) {
    errors.method = ['The method must be GET, POST, PUT, PATCH or DELETE.']
  }
  const url = typeof body.url === 'string' ? body.url : ''
  // §4.107 row 4: a literal non-public address is refused when saved.
  const literalPrivate = /^https:\/\/(169\.254\.|10\.|127\.|192\.168\.)/.test(url)
  const urlError = urlProblem(url, body.inputSchema) ?? (literalPrivate ? 'The URL must name a public host.' : null)
  if (urlError) {
    errors.url = [urlError]
  }
  if (typeof body.tier === 'string' && method !== '' && !tierAllowed(method, body.tier as MockTool['tier'])) {
    errors.tier = [`A ${method} tool is at least ${minimumTier(method)}.`]
  }
  return errors
}

/** The fields of a create or update body, checked as UserPackComponentChecks does (first problem per field). */
function checkFields(kind: Kind, body: Record<string, unknown>): Record<string, string[]> {
  const errors: Record<string, string[]> = {}
  const title = typeof body.title === 'string' ? body.title.trim() : ''
  if (!title) {
    errors.title = ['A title is required.']
  }
  if (kind === 'agents' && (typeof body.prompt !== 'string' || body.prompt.trim() === '')) {
    errors.prompt = ['A prompt is required.']
  }
  if (kind === 'artifacts') {
    const problemText = schemaProblem(body.schema)
    if (problemText) {
      errors.schema = [problemText]
    }
  }
  if (kind === 'tools') {
    Object.assign(errors, checkTool(body))
  }
  if (kind === 'rules') {
    const rule = checkRuleBody(body)
    Object.assign(errors, 'errors' in rule ? rule.errors : {})
  }
  if (kind === 'pipelines') {
    if (body.mode === 'canvas') {
      const canvas = body.canvas as { nodes?: unknown } | null | undefined
      if (typeof canvas !== 'object' || canvas === null || !Array.isArray(canvas.nodes)) {
        errors.canvas = ['A canvas pipeline needs its document: { nodes, edges }.']
      }
    } else if (typeof body.yaml !== 'string' || body.yaml.trim() === '') {
      errors.yaml = ['A yaml pipeline needs its YAML.']
    }
  }
  return errors
}

/** The stored component from a body (`key` and `version` given). */
function toComponent(kind: Kind, key: string, body: Record<string, unknown>, previous?: Component): Component {
  const version = nextVersion()
  const title = String(body.title).trim()
  switch (kind) {
    case 'agents': {
      const prompt = String(body.prompt)
      const old = previous as MockAgent | undefined
      return {
        key,
        title,
        description: typeof body.description === 'string' ? body.description : '',
        prompt,
        // FR-453: a changed prompt raises the prompt version by one.
        promptVersion: old ? (old.prompt === prompt ? old.promptVersion : old.promptVersion + 1) : 1,
        // FR-609: `llm` is the agent's provider and model (null: the project default); the free-text model is
        // deprecated and kept only when no `llm` is sent.
        ...agentLlm(body, old),
        tools: Array.isArray(body.tools) ? (body.tools as string[]) : [],
        usedBy: [],
        version,
      }
    }
    case 'artifacts':
      return {
        key,
        title,
        format: body.format as MockTemplate['format'],
        schema: (body.schema ?? null) as MockTemplate['schema'],
        skeleton: typeof body.skeleton === 'string' ? body.skeleton : null,
        approval: body.approval as MockTemplate['approval'],
        cascade: body.cascade as MockTemplate['cascade'],
        input: body.input === true,
        scope: body.scope as MockTemplate['scope'],
        usedBy: [],
        version,
      }
    case 'tools': {
      const method = String(body.method).toUpperCase()
      const headers = (body.headers ?? {}) as Record<string, string>
      return {
        key,
        title,
        description: String(body.description).trim(),
        inputSchema: body.inputSchema ?? { type: 'object' },
        method,
        url: String(body.url).trim(),
        headers,
        tier: (body.tier as MockTool['tier'] | null) ?? minimumTier(method),
        secretNames: secretNamesIn(Object.values(headers)),
        usedByAgents: [],
        version,
      }
    }
    case 'rules':
      return { key, title, type: body.type as MockRule['type'], definition: body.definition ?? {}, examples: body.examples ?? [], version }
    case 'flows':
      return { key, title, kind: body.kind as MockFlow['kind'], config: body.config ?? {}, usedBy: [], version }
    case 'pipelines':
      return body.mode === 'canvas'
        ? { key, title, mode: 'canvas', yaml: null, canvas: body.canvas ?? null, version }
        : { key, title, mode: 'yaml', yaml: String(body.yaml), canvas: null, version }
  }
}

const listOf = (pack: StoredUserPack, kind: Kind): Component[] => pack[kind]

/** FR-455: a tool as the API answers it, with the agents that may call it now. */
export const toolView = (pack: StoredUserPack, tool: MockTool): MockTool => ({
  ...tool,
  usedByAgents: pack.agents.filter((a) => a.tools.includes(tool.key)).map((a) => a.key).sort(),
})
/** Whether a flow's settings name `key` (as any string value, e.g. `agents: [writer]` or `aggregator: judge`). */
function namesKey(value: unknown, key: string): boolean {
  if (typeof value === 'string') {
    return value === key
  }
  if (Array.isArray(value)) {
    return value.some((v) => namesKey(v, key))
  }
  return typeof value === 'object' && value !== null && Object.values(value).some((v) => namesKey(v, key))
}

/**
 * §4.103, as UserPackUsage.UsersOf: the yaml pipelines naming `key`, in key order, then the flows arranging an agent as
 * `flow <key>` and (FR-455) the agents that may call a tool as `agent <key>`. Both `usedBy` and a refused delete use it.
 */
function usersOf(pack: StoredUserPack, kind: Kind, key: string): string[] {
  if (kind === 'pipelines') {
    return []
  }
  const pipelines = pack.pipelines.filter((p) => pipelineNames(p, key, pack.rules)).map((p) => p.key).sort()
  const flows = kind === 'agents' ? pack.flows.filter((f) => namesKey(f.config, key)).map((f) => `flow ${f.key}`).sort() : []
  const agents = kind === 'tools' ? pack.agents.filter((a) => a.tools.includes(key)).map((a) => `agent ${a.key}`).sort() : []
  return [...pipelines, ...flows, ...agents]
}

function view(pack: StoredUserPack, kind: Kind, c: Component): Component | Schemas['PackRuleDto'] {
  if (kind === 'tools') {
    return toolView(pack, c as MockTool)
  }
  if (kind === 'rules') {
    return { ...(c as MockRule), usedBy: usersOf(pack, kind, c.key), diagnostics: ruleDiagnostics(c as MockRule) }
  }
  return kind === 'pipelines' ? c : { ...c, usedBy: usersOf(pack, kind, c.key) }
}

/** FR-513: a rule save over a limit (§4.105: 20 checks, 20 examples and 256 KB of examples per rule). */
function ruleLimit(kind: Kind, body: Record<string, unknown>): Response | null {
  const rule = kind === 'rules' ? checkRuleBody(body) : null
  return rule && 'limit' in rule ? problem(409, 'LIMIT_EXCEEDED', "The rule is over a limit.", { reason: rule.limit }) : null
}
function setList(pack: StoredUserPack, kind: Kind, list: Component[]) {
  ;(pack as unknown as Record<Kind, Component[]>)[kind] = list
  pack.version = nextVersion()
}

export const packDto = (pack: StoredUserPack): Schemas['UserPackDto'] => ({
  id: pack.id,
  slug: pack.slug,
  title: pack.title,
  counts: {
    agents: pack.agents.length,
    artifacts: pack.artifacts.length,
    tools: pack.tools.length,
    rules: pack.rules.length,
    flows: pack.flows.length,
    pipelines: pack.pipelines.length,
    secrets: pack.secrets.length,
  },
  version: pack.version,
  readiness: withRules(pack, packReadiness(pack)),
  source: pack.source,
  origin: pack.origin,
})

/** FR-514: rules in the readiness: their problem counts, the unused ones, and no run or publish while one has a problem. */
function withRules(pack: StoredUserPack, base: Schemas['UserPackReadinessDto']): Schemas['UserPackReadinessDto'] {
  const rules = rulesReadiness(pack)
  const ok = rules.every((r) => r.errors === 0)
  const unused = pack.rules.filter((r) => !pack.pipelines.some((p) => pipelineNames(p, r.key, pack.rules))).map((r) => ({ kind: 'rule', key: r.key }))
  return { ...base, unusedComponents: [...base.unusedComponents, ...unused], rules, canRun: base.canRun && ok, canPublish: base.canPublish && ok }
}

function componentHandlers(kind: Kind) {
  const base = `*/api/engine-projects/:id/pack/${kind}`
  return [
    http.get(base, ({ request, params }) => {
      const r = packAccess(params.id, request, false)
      return r instanceof Response ? r : HttpResponse.json(listOf(r.pack, kind).map((c) => view(r.pack, kind, c)))
    }),
    http.get(`${base}/:key`, ({ request, params }) => {
      const r = packAccess(params.id, request, false)
      if (r instanceof Response) {
        return r
      }
      const item = listOf(r.pack, kind).find((c) => c.key === params.key)
      return item ? HttpResponse.json(view(r.pack, kind, item)) : notFound()
    }),
    http.post(base, async ({ request, params }) => {
      const r = packAccess(params.id, request, true)
      if (r instanceof Response) {
        return r
      }
      const body = (await record(request)) as Record<string, unknown>
      const key = typeof body.key === 'string' ? body.key : ''
      const errors = checkFields(kind, body)
      if (!keyPattern(kind).test(key)) {
        errors.key = ['The key must be lower case, 2–40 characters.']
      }
      if (Object.keys(errors).length > 0) {
        return validation(errors)
      }
      const over = ruleLimit(kind, body)
      if (over) {
        return over
      }
      const list = listOf(r.pack, kind)
      if (list.some((c) => c.key === key)) {
        return problem(409, 'CONFLICT', `'${key}' is already used in this pack.`, { errors: { key: [`'${key}' is already used in this pack.`] } })
      }
      if (list.length >= limits[kind]) {
        return problem(409, 'LIMIT_EXCEEDED', `The pack is at its limit of ${String(limits[kind])} ${kind}.`, { reason: kind })
      }
      const created = toComponent(kind, key, body)
      setList(r.pack, kind, [...list, created].sort((x, y) => x.key.localeCompare(y.key)))
      return HttpResponse.json(view(r.pack, kind, created), { status: 201 })
    }),
    http.put(`${base}/:key`, async ({ request, params }) => {
      const r = packAccess(params.id, request, true)
      if (r instanceof Response) {
        return r
      }
      const list = listOf(r.pack, kind)
      const current = list.find((c) => c.key === params.key)
      if (!current) {
        return notFound()
      }
      const body = (await record(request)) as Record<string, unknown>
      const errors = checkFields(kind, body)
      if (Object.keys(errors).length > 0) {
        return validation(errors)
      }
      const over = ruleLimit(kind, body)
      if (over) {
        return over
      }
      if (body.version !== current.version) {
        return stale()
      }
      const saved = toComponent(kind, current.key, body, current)
      setList(r.pack, kind, list.map((c) => (c.key === current.key ? saved : c)))
      return HttpResponse.json(view(r.pack, kind, saved))
    }),
    http.delete(`${base}/:key`, ({ request, params }) => {
      const r = packAccess(params.id, request, true)
      if (r instanceof Response) {
        return r
      }
      const list = listOf(r.pack, kind)
      const current = list.find((c) => c.key === params.key)
      if (!current) {
        return notFound()
      }
      const users = usersOf(r.pack, kind, current.key)
      if (users.length > 0) {
        return problem(409, 'CONFLICT', `'${current.key}' is used by ${users.join(', ')}; remove it there first.`, { details: users })
      }
      const version = new URL(request.url).searchParams.get('version')
      if (version !== null && Number(version) !== current.version) {
        return stale()
      }
      setList(r.pack, kind, list.filter((c) => c.key !== current.key))
      return new HttpResponse(null, { status: 204 })
    }),
  ]
}

/** An uploaded text file. */
interface Upload {
  name: string
  text: string
}

/**
 * The `files` parts of a multipart body, parsed by hand: under jsdom, undici's `request.formData()` rejects the File
 * entries it builds. Pack files are UTF-8 text. jsdom also drops each part's name and text (they arrive as empty
 * `blob` parts), so the files the test staged with `packFile` stand in for them, by position.
 */
async function uploadsOf(request: Request): Promise<Upload[]> {
  const boundary = /boundary=(?:"([^"]+)"|([^;]+))/.exec(request.headers.get('Content-Type') ?? '')
  const marker = boundary?.[1] ?? boundary?.[2]
  if (!marker) {
    return []
  }
  const body = await request.text()
  return body
    .split(`--${marker}`)
    .slice(1, -1)
    .flatMap((part) => {
      const at = part.indexOf('\r\n\r\n')
      const headers = part.slice(0, at)
      const name = /name="([^"]*)"/.exec(headers)?.[1]
      const filename = /filename="([^"]*)"/.exec(headers)?.[1]
      return name === 'files' && filename !== undefined ? [{ name: filename, text: part.slice(at + 4).replace(/\r\n$/, '') }] : []
    })
}

/** One uploaded file as components or problems (single files by their FR-462 path names; zips by `userPacksDb.zips`). */
function readUpload({ name, text }: Upload): MockZip {
  const key = name.replace(/\.(md|schema\.json|tool\.json|rule\.yaml|flow\.yaml|pipeline\.yaml)$/, '')
  if (name.endsWith('.zip')) {
    return userPacksDb.zips[name] ?? { problems: [{ path: name, message: 'The zip is empty.' }] }
  }
  if (name.endsWith('.md')) {
    const front = /^---\n([\s\S]*?)\n---\n?([\s\S]*)$/.exec(text)
    if (!front) {
      return { problems: [{ path: name, message: "An agent file starts with front matter between '---' lines (title, description, model, tools), then the prompt." }] }
    }
    const title = /title:\s*(.+)/.exec(front[1] ?? '')?.[1]?.trim() ?? key
    return { agents: [{ key, title, description: '', prompt: front[2] ?? '', promptVersion: 1, model: null, tools: [], usedBy: [], version: nextVersion(), llm: null, llmWarning: null }] }
  }
  if (name.endsWith('.tool.json')) {
    try {
      const body = JSON.parse(text) as Record<string, unknown>
      return { tools: [toComponent('tools', key, { title: key, ...body }) as MockTool] }
    } catch {
      return { problems: [{ path: name, message: 'The file is not valid JSON.' }] }
    }
  }
  if (name.endsWith('.schema.json')) {
    try {
      const schema = JSON.parse(text) as MockTemplate['schema']
      return { artifacts: [{ key, title: key, format: 'json', schema, skeleton: null, approval: 'required', cascade: 'downstream', input: false, scope: 'run', usedBy: [], version: nextVersion() }] }
    } catch {
      return { problems: [{ path: name, message: 'The file is not valid JSON.' }] }
    }
  }
  if (name.endsWith('.rule.yaml')) {
    return { rules: [{ ...readRuleFile(key, text), version: nextVersion() }] }
  }
  if (name.endsWith('.flow.yaml')) {
    const kind = (/kind:\s*(\w+)/.exec(text)?.[1] ?? 'ensemble') as MockFlow['kind']
    return { flows: [{ key, title: key, kind, config: {}, usedBy: [], version: nextVersion() }] }
  }
  if (name.endsWith('.pipeline.yaml')) {
    return { pipelines: [{ key, title: key, mode: 'yaml', yaml: text, canvas: null, version: nextVersion() }] }
  }
  return { problems: [{ path: name, message: 'This file type is not part of a pack.' }] }
}

const transferHandlers = [
  http.post('*/api/engine-projects/:id/pack/import', async ({ request, params }) => {
    const r = packAccess(params.id, request, true)
    if (r instanceof Response) {
      return r
    }
    const confirm = new URL(request.url).searchParams.get('confirm') === 'true'
    const parts = await uploadsOf(request)
    const files = parts.map((part, i) => (part.name === 'blob' ? (userPacksDb.staged[i] ?? part) : part))
    userPacksDb.imports.push({ projectId: r.a.project.id, files: files.map((f) => f.name), confirm })
    const uploads = files.map(readUpload)
    const problems = uploads.flatMap((u) => u.problems ?? [])
    if (files.length === 0) {
      problems.push({ path: '', message: 'Choose a file to import.' })
    }
    if (problems.length > 0) {
      return HttpResponse.json<Schemas['PackImportProblemDetailsDto']>(
        { title: 'The upload has problems; nothing was imported.', status: 400, errorCode: 'IMPORT_INVALID', problems, details: problems.map((p) => p.message) },
        { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
      )
    }
    const added: Schemas['PackComponentRefDto'][] = []
    const replaced: Schemas['PackComponentRefDto'][] = []
    const kinds: Kind[] = ['agents', 'artifacts', 'tools', 'rules', 'flows', 'pipelines']
    for (const kind of kinds) {
      for (const c of uploads.flatMap((u) => (u[kind] ?? []) as Component[])) {
        ;(listOf(r.pack, kind).some((x) => x.key === c.key) ? replaced : added).push({ kind: refKinds[kind], key: c.key })
      }
    }
    if (replaced.length > 0 && !confirm) {
      return HttpResponse.json<Schemas['PackImportProblemDetailsDto']>(
        { title: 'The import replaces components. Confirm to replace them.', status: 409, errorCode: 'CONFLICT', reason: 'confirm_replace', replaces: replaced },
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
      )
    }
    for (const kind of kinds) {
      const incoming = uploads.flatMap((u) => (u[kind] ?? []) as Component[])
      const keep = listOf(r.pack, kind).filter((x) => !incoming.some((c) => c.key === x.key))
      setList(r.pack, kind, [...keep, ...incoming].sort((x, y) => x.key.localeCompare(y.key)))
    }
    return HttpResponse.json<Schemas['PackImportResultDto']>({ added, replaced, pack: packDto(r.pack) })
  }),
  http.get('*/api/engine-projects/:id/pack/export', ({ request, params }) => {
    const r = packAccess(params.id, request, false)
    if (r instanceof Response) {
      return r
    }
    userPacksDb.exports += 1
    return new HttpResponse(new Uint8Array([0x50, 0x4b, 0x05, 0x06]), {
      headers: { 'Content-Type': 'application/zip', 'Content-Disposition': 'attachment; filename="triage-pack.zip"' },
    })
  }),
]

/** FR-466: a draft pipeline's summary as `GET /api/pipelines?projectId=` lists it (hash per saved version). */
const draftSummary = (p: MockPipeline): Schemas['PipelineSummaryDto'] => ({
  id: p.key,
  title: p.title,
  version: 1,
  hash: `draft-${p.key}-${String(p.version)}`,
  packId: 'user.0f0e0d',
  runControl: 'engine',
})

/** The user pack of the project a request names in `projectId`, if it has one. */
const draftPack = (request: Request) => {
  const projectId = new URL(request.url).searchParams.get('projectId')
  return projectId ? packOfProject(projectId) : undefined
}

/**
 * FR-466: the draft pipeline handlers. They fall through for any project without a user pack, so a test that installs
 * the run-control definition handlers (`server.use`) re-installs these after them.
 */
export const userPackDraftHandlers = [
  // FR-466: a user pack's project lists its pipelines that compile; anything else falls through to the registry.
  http.get('*/api/pipelines', ({ request }) => {
    const pack = draftPack(request)
    if (!pack) {
      return undefined
    }
    const a = access(pack.projectId)
    if (a instanceof Response) {
      return a
    }
    return HttpResponse.json(pack.pipelines.filter((p) => compiles(pack, p)).map(draftSummary))
  }),
  http.get('*/api/pipelines/:pipelineId/definitions/:hash', ({ request, params }) => {
    const pack = draftPack(request)
    const pipeline = pack?.pipelines.find((p) => draftSummary(p).hash === params.hash)
    if (!pack || !pipeline) {
      return undefined
    }
    return HttpResponse.json<Schemas['PipelineDefinitionDto']>({ ...intakeDefinition, pipelineId: pipeline.key, title: pipeline.title, hash: String(params.hash), packId: 'user.0f0e0d' })
  }),
  // FR-466: a draft run of a pipeline with errors (only that pipeline's diagnostics; others' errors don't block it).
  http.post('*/api/projects/:id/pipeline-runs', async ({ request, params }) => {
    const pack = packOfProject(String(params.id))
    if (!pack) {
      return undefined
    }
    const body = (await request.clone().json().catch(() => ({}))) as { pipelineId?: unknown }
    const pipelineId = typeof body.pipelineId === 'string' ? body.pipelineId : ''
    const pipeline = pack.pipelines.find((p) => p.key === pipelineId)
    const own = pack.diagnostics.filter((d) => !/^[a-z][a-z0-9-]*: /.test(d) || d.startsWith(`${pipelineId}: `))
    const details = [...own, ...(pipeline ? pipelineDiagnostics(pack, pipeline).map((d) => `${pipelineId}: ${d.message}`) : [])]
    // FR-514 (UserPackRuns.Invalid): a rule with a problem blocks every draft run; only rules → the title names them.
    const rules = rulesBlockingRun(pack)
    if (details.length === 0 && !rules) {
      return undefined
    }
    const title = details.length === 0 && rules ? rules.title : "Fix the pipeline's errors first."
    return problem(409, 'PACK_INVALID', title, { details: [...details, ...(rules?.details ?? [])] })
  }),
]

export const userPackHandlers = [
  http.get('*/api/engine-projects/:id/pack', ({ request, params }) => {
    const r = packAccess(params.id, request, false)
    return r instanceof Response ? r : HttpResponse.json(packDto(r.pack))
  }),
  http.patch('*/api/engine-projects/:id/pack', async ({ request, params }) => {
    const r = packAccess(params.id, request, true)
    if (r instanceof Response) {
      return r
    }
    const body = (await record(request)) as Schemas['UpdateUserPackRequest']
    if (!body.title?.trim()) {
      return validation({ title: ['A title is required.'] })
    }
    if (body.version !== r.pack.version) {
      return stale()
    }
    r.pack.title = body.title.trim()
    r.pack.version = nextVersion()
    return HttpResponse.json(packDto(r.pack))
  }),
  ...transferHandlers,
  validateHandler(packOfProject),
  ...componentHandlers('agents'),
  ...componentHandlers('artifacts'),
  ...componentHandlers('tools'),
  ...componentHandlers('rules'),
  ...componentHandlers('flows'),
  ...componentHandlers('pipelines'),
  ...userPackDraftHandlers,
]
