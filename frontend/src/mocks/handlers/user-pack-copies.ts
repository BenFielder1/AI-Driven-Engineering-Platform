import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { antiforgeryFailure } from './auth'
import { problem } from './problem'
import { access, record, type Access } from './projects'
import { packReadiness } from './user-pack-canvas'
import { nextVersion, packOfProject, userPacksDb, type StoredUserPack } from './user-pack-store'

/**
 * FR-622, FR-624, FR-626 (1.1.0 M131): the Pack page summary, discarding a project copy's changes, the official
 * built-ins, and the project copy a first save makes (UserPackEditor.Copies). An official pack's project keeps its
 * content in the mocks' store with `source: 'official'`, as the API reads it from the registry.
 */

type Granted = Exclude<Access, Response>

/** The host of a tool URL template (`{name}` placeholders filled in), or `null` when it isn't a URL. */
function hostOf(url: string): string | null {
  try {
    return new URL(url.replace(/\{[^}]*\}/g, 'x')).host
  } catch {
    return null
  }
}

/** FR-626: the Pack page as PackPageBuilder works it out from the content, with the test's `page` fields over it. */
export function packSummary(pack: StoredUserPack): Schemas['PackPageDto'] {
  const readiness = packReadiness(pack)
  const tools = pack.tools.map((t) => ({ key: t.key, title: t.title, description: t.description, method: t.method, host: hostOf(t.url), tier: t.tier }))
  const artifacts = pack.artifacts.map((a) => ({ key: a.key, title: a.title, format: a.format, scope: a.scope, approval: a.approval, input: a.input }))
  const missing = [
    ...(pack.pipelines.length === 0 ? ['Add a pipeline.'] : []),
    ...pack.broken.map((key) => `Pipeline ${key} has problems.`),
    ...pack.secrets.filter((s) => !s.hasValue).map((s) => `Secret ${s.name} has no value.`),
  ]
  return {
    source: pack.source,
    title: pack.title,
    purpose: null,
    version: pack.source === 'official' ? null : pack.version,
    pipelines: pack.pipelines.map((p) => ({ key: p.key, title: p.title, graph: null, errors: pack.broken.includes(p.key) ? 1 : 0 })),
    agents: pack.agents.map((a) => ({ key: a.key, title: a.title, purpose: a.description, model: a.model, provider: null, tools: a.tools, reads: [], writes: [] })),
    gates: [],
    inputs: artifacts.filter((a) => a.input || a.scope === 'project'),
    artifacts,
    rules: pack.rules.map((r) => ({ key: r.key, title: r.title, type: r.type, words: [`${r.title}.`], hosts: [] })),
    tools,
    hosts: [...new Set(tools.flatMap((t) => (t.host ? [t.host] : [])))].sort(),
    secrets: pack.secrets.map((s) => ({ name: s.name, description: s.description, providedBy: s.providedBy, hosts: s.confirmedHosts })),
    builtIns: pack.origin === null ? [] : userPacksDb.builtIns.filter((b) => b.packId === pack.origin),
    copy: pack.source === 'copy' ? pack.copy : null,
    draft: pack.source === 'official' ? null : { canRun: readiness.canRun && missing.length === 0, complete: missing.length === 0, missing },
    ...pack.page,
  }
}

/**
 * FR-624, D-1.1.0-39: a write on a project that follows an official pack makes its copy first. `copyProblems` refuses it
 * with 409 PACK_INVALID (nothing kept). The project then points at the copy (a user pack).
 */
export function ensureCopy(a: Granted, pack: StoredUserPack): Response | null {
  if (pack.source !== 'official') {
    return null
  }
  if (pack.copyProblems.length > 0) {
    return problem(409, 'PACK_INVALID', "The copy couldn't run.", { details: pack.copyProblems })
  }
  pack.source = 'copy'
  pack.copy ??= {
    originPackId: '00000000-0000-7000-8000-00000000c0de',
    originSlug: pack.origin ?? '',
    originTitle: pack.title,
    newerOriginAvailable: false,
    differences: [],
    originUpdates: [],
  }
  pack.version = nextVersion()
  if (a.project.pack) {
    a.project.pack = { ...a.project.pack, kind: 'user', slug: null }
  }
  return null
}

export const userPackCopyHandlers = [
  http.get('*/api/packs/built-ins', () => HttpResponse.json(userPacksDb.builtIns)),
  http.get('*/api/engine-projects/:id/pack/summary', ({ params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    if (a.project.kind !== 'engine') {
      return problem(409, 'PROJECT_KIND_MISMATCH', 'A Build project has no Pack page.')
    }
    const pack = packOfProject(a.project.id)
    return pack ? HttpResponse.json(packSummary(pack)) : problem(404, 'NOT_FOUND', 'The project has no pack.')
  }),
  http.post('*/api/engine-projects/:id/pack/discard-changes', async ({ request, params }) => {
    const a = access(params.id)
    if (a instanceof Response) {
      return a
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    if (a.level !== 'owner' && a.level !== 'admin') {
      return problem(403, 'FORBIDDEN', 'Only Owners discard a copy.')
    }
    const pack = packOfProject(a.project.id)
    if (pack?.source !== 'copy') {
      return problem(409, 'PROJECT_KIND_MISMATCH', "This project's pack isn't an edited copy of an official pack.")
    }
    const body = (await record(request)) as Schemas['DiscardPackChangesRequest']
    userPacksDb.discards.push({ projectId: a.project.id, version: body.version })
    if (body.version !== pack.version) {
      return problem(409, 'CONFLICT', 'The copy changed since.')
    }
    pack.source = 'official'
    pack.copy = null
    pack.version = nextVersion()
    if (a.project.pack) {
      a.project.pack = { ...a.project.pack, kind: 'official', slug: pack.origin }
    }
    return HttpResponse.json(packSummary(pack))
  }),
]
