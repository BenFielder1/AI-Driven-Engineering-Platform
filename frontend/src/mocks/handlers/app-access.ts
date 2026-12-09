import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { appsDb } from './apps'
import { antiforgeryFailure, currentUser, unauthenticated } from './auth'
import { marketDb, maySee } from './marketplace'
import { problem } from './problem'
import { record } from './projects'
import { packAccess } from './user-packs'

/**
 * 1.0.0 M102 (FR-486–FR-488, FR-523): an app's grants, the publisher's view with block and unblock, and an app's own
 * secret values, as AppAccessEndpoints and PackAccessEndpoints answer them (the order of checks is PROGRESS M102a's).
 */

type GrantState = Schemas['AppPackAccessState']
type SecretDto = Schemas['AppPackSecretDto']

interface StoredGrant {
  appId: string
  packId: string
  slug: string
  title: string
  official: boolean
  state: GrantState
  grantedAt: string
  changedAt: string
  /** The publisher's view of an app that isn't one of the mock user's (another account's app). */
  appName?: string
  ownerName?: string | null
  runsLast30Days: Schemas['PackAccessRunCountDto'][]
}

/** A workflow's secret as its latest version declares it (only `either` and `consumer` reach an app). */
interface PackSecretDef {
  name: string
  description: string | null
  providedBy: Schemas['PackSecretProvider']
  hosts: string[]
}

interface StoredValue {
  value: string
  confirmedHosts: string[]
  updatedAt: string
}

export const accessDb = {
  grants: [] as StoredGrant[],
  /** Secrets of each workflow's latest version, by slug. */
  packSecrets: new Map<string, PackSecretDef[]>(),
  /** An app's values, by `appId|slug|name`. */
  values: new Map<string, StoredValue>(),
  /** Every request body the secrets endpoints received (to assert what was sent). */
  secretBodies: [] as Schemas['SetAppPackSecretRequest'][],
}

export function resetAccessDb() {
  accessDb.grants = []
  accessDb.packSecrets = new Map()
  accessDb.values = new Map()
  accessDb.secretBodies = []
}

const now = () => new Date().toISOString()
const valueKey = (appId: string, slug: string, name: string) => `${appId}|${slug}|${name}`

/** Seeds a grant for `appId` on a workflow (another account's app gets `appName`/`ownerName` for the publisher's view). */
export function seedGrant(appId: string, pack: { packId: string; slug: string; title?: string; official?: boolean }, overrides: Partial<StoredGrant> = {}): StoredGrant {
  const grant: StoredGrant = {
    appId,
    packId: pack.packId,
    slug: pack.slug,
    title: pack.title ?? 'Acme triage',
    official: pack.official ?? false,
    state: 'active',
    grantedAt: '2026-12-02T10:00:00Z',
    changedAt: '2026-12-02T10:00:00Z',
    runsLast30Days: [],
    ...overrides,
  }
  accessDb.grants.push(grant)
  syncWorkflowCount(appId)
  return grant
}

/** Seeds the secrets the latest version of `slug` declares. */
export function seedPackSecrets(slug: string, secrets: PackSecretDef[]) {
  accessDb.packSecrets.set(slug, secrets)
}

/** Seeds an app's stored value (confirmed for `confirmedHosts`). */
export function seedSecretValue(appId: string, slug: string, name: string, value: string, confirmedHosts: string[]) {
  accessDb.values.set(valueKey(appId, slug, name), { value, confirmedHosts: [...confirmedHosts].sort(), updatedAt: '2026-12-03T10:00:00Z' })
}

function syncWorkflowCount(appId: string) {
  const app = appsDb.apps.find((a) => a.id === appId)
  if (app) {
    app.workflowCount = accessDb.grants.filter((g) => g.appId === appId && g.state === 'active').length
  }
}

const toGrantDto = (g: StoredGrant): Schemas['AppGrantDto'] => ({
  packId: g.packId,
  slug: g.slug,
  title: g.title,
  official: g.official,
  scope: `pack:${g.slug}`,
  state: g.state,
  grantedAt: g.grantedAt,
  changedAt: g.changedAt,
})

/** FR-488: the publisher's view: no client id, run id, input, subject or secret value. */
function toPublisherDto(g: StoredGrant): Schemas['PackAccessAppDto'] {
  const app = appsDb.apps.find((a) => a.id === g.appId)
  return {
    appId: g.appId,
    appName: g.appName ?? app?.name ?? 'Unknown app',
    ownerName: g.ownerName === undefined ? (currentUser()?.name ?? null) : g.ownerName,
    state: g.state,
    grantedAt: g.grantedAt,
    changedAt: g.changedAt,
    runsLast30Days: g.runsLast30Days,
  }
}

function toSecretDto(appId: string, slug: string, def: PackSecretDef): SecretDto {
  const stored = accessDb.values.get(valueKey(appId, slug, def.name))
  const confirmed = new Set(stored?.confirmedHosts ?? [])
  return {
    name: def.name,
    description: def.description,
    providedBy: def.providedBy,
    hosts: def.hosts,
    state: stored === undefined ? 'not_set' : def.hosts.every((h) => confirmed.has(h)) ? 'set' : 'needs_confirming',
    last4: stored === undefined ? null : stored.value.slice(-4),
    confirmedHosts: stored?.confirmedHosts ?? [],
    updatedAt: stored?.updatedAt ?? null,
  }
}

/** The signed-in user's app, else 404 (another user's app looks the same as none). */
function ownApp(id: unknown) {
  const user = currentUser()
  return appsDb.apps.find((a) => a.id === id && a.ownerId === user?.id) ?? problem(404, 'NOT_FOUND', 'The app was not found.')
}

const latest = (grants: StoredGrant[]) => grants.toSorted((a, b) => b.changedAt.localeCompare(a.changedAt))

/** The publisher's pack and grant for a block or unblock (Owner only). */
function publisherGrant(id: unknown, appId: unknown, request: Request) {
  const r = packAccess(id, request, true)
  if (r instanceof Response) {
    return r
  }
  if (r.a.level !== 'owner' && r.a.level !== 'admin') {
    return problem(403, 'FORBIDDEN', 'Only project Owners block apps.')
  }
  return accessDb.grants.find((g) => g.packId === r.pack.id && g.appId === appId) ?? problem(404, 'NOT_FOUND', 'The app has no grant for the pack.')
}

export const appAccessHandlers = [
  // FR-486, FR-500: the app's grants.
  http.get('*/api/apps/:appId/access', ({ params }) => {
    if (!currentUser()) return unauthenticated()
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    return HttpResponse.json<Schemas['AppGrantDto'][]>(latest(accessDb.grants.filter((g) => g.appId === app.id)).map(toGrantDto))
  }),

  // FR-486: request access. PROGRESS M102a: 404 hidden, 403 blocked, 200 already active, 409 unlisted, 409 over 50.
  http.post('*/api/apps/:appId/access', async ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    const body = (await record(request)) as Schemas['RequestAppAccessRequest']
    const listing = marketDb.listings.find((l) => l.listing.slug === body.packSlug && maySee(l))
    if (!listing) return problem(404, 'NOT_FOUND', 'The workflow was not found.')
    const existing = accessDb.grants.find((g) => g.appId === app.id && g.packId === listing.listing.packId)
    if (existing?.state === 'blocked') return problem(403, 'ACCESS_BLOCKED', 'The publisher blocked this app.')
    if (existing?.state === 'active') return HttpResponse.json<Schemas['AppGrantDto']>(toGrantDto(existing))
    if (listing.status !== 'listed') return problem(409, 'PACK_NOT_LISTED', 'The workflow is not listed.')
    if (accessDb.grants.filter((g) => g.appId === app.id && g.state === 'active').length >= 50) {
      return problem(409, 'LIMIT_EXCEEDED', 'An app holds at most 50 grants.', { reason: 'grants' })
    }
    const at = now()
    const grant =
      existing ?? seedGrant(app.id, { packId: listing.listing.packId, slug: listing.listing.slug, title: listing.listing.title, official: listing.listing.official }, { grantedAt: at })
    grant.state = 'active'
    grant.changedAt = at
    syncWorkflowCount(app.id)
    return HttpResponse.json<Schemas['AppGrantDto']>(toGrantDto(grant), { status: 201 })
  }),

  // FR-487: remove (a repeat is a no-op; blocked or revoked is 409 CONFLICT).
  http.delete('*/api/apps/:appId/access/:slug', ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    const grant = accessDb.grants.find((g) => g.appId === app.id && g.slug === params.slug)
    if (!grant) return problem(404, 'NOT_FOUND', 'The app has no grant for the workflow.')
    if (grant.state === 'blocked' || grant.state === 'revoked') return problem(409, 'CONFLICT', 'The grant has already ended.')
    grant.state = 'removed'
    grant.changedAt = now()
    syncWorkflowCount(app.id)
    return new HttpResponse(null, { status: 204 })
  }),

  // FR-523: the workflow's secrets an app may provide (browser session only; a grant in any state).
  http.get('*/api/apps/:appId/access/:slug/secrets', ({ params }) => {
    if (!currentUser()) return unauthenticated()
    if (appsDb.viaPat) return problem(403, 'FORBIDDEN', "You don't have permission to do that.")
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    const slug = String(params.slug)
    if (!accessDb.grants.some((g) => g.appId === app.id && g.slug === slug)) return problem(404, 'NOT_FOUND', 'The app has no grant for the workflow.')
    const defs = (accessDb.packSecrets.get(slug) ?? []).filter((d) => d.providedBy !== 'publisher')
    return HttpResponse.json<SecretDto[]>(defs.map((d) => toSecretDto(app.id, slug, d)))
  }),

  http.put('*/api/apps/:appId/access/:slug/secrets/:name', async ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = (appsDb.viaPat ? problem(403, 'FORBIDDEN', "You don't have permission to do that.") : null) ?? antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    const slug = String(params.slug)
    const def = accessDb.packSecrets.get(slug)?.find((d) => d.name === params.name)
    if (!def || !accessDb.grants.some((g) => g.appId === app.id && g.slug === slug)) return problem(404, 'NOT_FOUND', 'The secret was not found.')
    if (def.providedBy === 'publisher') {
      return problem(400, 'VALIDATION', 'The publisher provides it.', { errors: { name: ['The publisher provides it, so an app can’t give its own value.'] } })
    }
    const body = (await record(request)) as Schemas['SetAppPackSecretRequest']
    accessDb.secretBodies.push(body)
    const key = valueKey(app.id, slug, def.name)
    const stored = accessDb.values.get(key)
    if (body.value === null ? stored === undefined : body.value.trim() === '' || /[^\x20-\x7e]/.test(body.value)) {
      return problem(400, 'VALIDATION', 'The value is invalid.', { errors: { value: ['A value is required.'] } })
    }
    // ConsumerSecretRules: a value is at least 8 characters (else its last 4 would show most of it).
    if (body.value !== null && body.value.length < 8) {
      return problem(400, 'VALIDATION', 'The value is invalid.', { errors: { value: ['Use at least 8 characters.'] } })
    }
    const hosts = [...(body.confirmHosts ?? [])].sort()
    if (JSON.stringify(hosts) !== JSON.stringify([...def.hosts].sort())) {
      return problem(400, 'VALIDATION', 'Confirm exactly the hosts listed.', {
        errors: { confirmHosts: [`Confirm exactly the hosts the workflow sends it to: ${def.hosts.join(', ')}. Reload the page if they changed.`] },
      })
    }
    accessDb.values.set(key, { value: body.value ?? stored?.value ?? '', confirmedHosts: hosts, updatedAt: now() })
    return HttpResponse.json<SecretDto>(toSecretDto(app.id, slug, def))
  }),

  http.delete('*/api/apps/:appId/access/:slug/secrets/:name', ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = (appsDb.viaPat ? problem(403, 'FORBIDDEN', "You don't have permission to do that.") : null) ?? antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    accessDb.values.delete(valueKey(app.id, String(params.slug), String(params.name)))
    return new HttpResponse(null, { status: 204 })
  }),

  // FR-488: the publisher's view (Owners).
  http.get('*/api/engine-projects/:id/pack/access', ({ request, params }) => {
    const r = packAccess(params.id, request, false)
    if (r instanceof Response) return r
    if (r.a.level !== 'owner' && r.a.level !== 'admin') return problem(403, 'FORBIDDEN', 'Only project Owners see the apps with access.')
    return HttpResponse.json<Schemas['PackAccessAppDto'][]>(latest(accessDb.grants.filter((g) => g.packId === r.pack.id)).map(toPublisherDto))
  }),

  // FR-487, §4.109: block (active | removed → blocked; a repeat is a no-op; revoked is 409) and unblock (→ removed).
  http.post('*/api/engine-projects/:id/pack/access/:appId/:action', ({ request, params }) => {
    if (params.action !== 'block' && params.action !== 'unblock') return undefined
    const grant = publisherGrant(params.id, params.appId, request)
    if (grant instanceof Response) return grant
    if (params.action === 'block' ? grant.state === 'revoked' : grant.state !== 'blocked') {
      return problem(409, 'CONFLICT', 'That transition is not allowed.')
    }
    if (params.action === 'unblock' || grant.state !== 'blocked') {
      grant.state = params.action === 'block' ? 'blocked' : 'removed'
      grant.changedAt = now()
      syncWorkflowCount(grant.appId)
    }
    return HttpResponse.json<Schemas['PackAccessAppDto']>(toPublisherDto(grant))
  }),
]
