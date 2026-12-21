import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { currentUser, nextId } from './auth'
import { problem } from './problem'
import { record } from './projects'
import { userPacksDb, type StoredUserPack } from './user-pack-store'
import { packAccess, validation } from './user-packs'

/**
 * 1.0.0 M101 (FR-479–FR-485): the marketplace and a user pack's publishing, as PackPublishingEndpoints and
 * MarketplaceEndpoints answer them. Browse and detail serve the listings a test seeds (already the ones the caller may
 * see, §4.108: the visibility rule is the API's); publishing keeps versions, the listing and invites per user pack.
 */

type ListingDetail = Schemas['MarketplaceListingDetailDto']

interface Publishing {
  versions: Schemas['PackVersionDto'][]
  listing: Schemas['PackListingDto']
  invites: Schemas['PackInviteDto'][]
  /** The pack's content `version` token at the last publish (an unchanged draft is 409 CONFLICT). */
  publishedAt: number | null
}

export const marketDb = {
  /** Listings the caller may see; browse leaves out `unlisted` ones (they open only by direct link). */
  listings: [] as ListingDetail[],
  /** Every browse request URL, in order (for asserting the filters sent). */
  requests: [] as URL[],
  /** Publishing state by user pack id. */
  publishing: new Map<string, Publishing>(),
  /**
   * §4.108 for private listings, by pack id: the invited addresses. A private listing with an entry is seen only by an
   * admin or an account whose verified email is invited (trimmed, case-insensitive); one without is seeded as visible.
   */
  invites: new Map<string, string[]>(),
}

/** §4.108, as far as the mocks model it: whether the signed-in user may see `listing` (else browse omits it, detail 404s). */
export function maySee(listing: ListingDetail): boolean {
  const invited = marketDb.invites.get(listing.listing.packId)
  if (listing.listing.visibility === 'public' || invited === undefined) {
    return true
  }
  const user = currentUser()
  if (!user) {
    return false
  }
  const email = user.email.trim().toLowerCase()
  return user.systemRole === 'admin' || (user.emailVerified === true && invited.some((e) => e.trim().toLowerCase() === email))
}

export function resetMarketDb() {
  marketDb.listings = []
  marketDb.requests = []
  marketDb.publishing = new Map()
  marketDb.invites = new Map()
}

/** Seeds a private listing with its invite list, so §4.108 decides who sees it. */
export function seedPrivateListing(invited: string[], overrides: Partial<Schemas['MarketplaceListingDto']> = {}): ListingDetail {
  const listing = seedListing({ visibility: 'private', seenAs: 'invited', ...overrides })
  marketDb.invites.set(listing.listing.packId, invited)
  return listing
}

/** Seeds a visible listing (public, listed, user-published unless overridden). */
export function seedListing(
  overrides: Partial<Schemas['MarketplaceListingDto']> = {},
  extra: Partial<Omit<ListingDetail, 'listing'>> = {},
): ListingDetail {
  const slug = overrides.slug ?? 'acme-triage'
  const listing: ListingDetail = {
    listing: {
      packId: nextId(),
      slug,
      title: 'Acme triage',
      summary: 'Sorts support tickets by urgency.',
      tags: ['support'],
      official: false,
      visibility: 'public',
      publisher: 'Ana Acme',
      latestVersion: '1.2.0',
      seenAs: 'public',
      ...overrides,
    },
    description: '# What it does\n\nReads a ticket and **tags** it.',
    status: 'listed',
    detail: {
      scope: `pack:${slug}`,
      pipelines: [
        {
          id: `${slug}.triage`,
          key: 'triage',
          title: 'Triage a ticket',
          inputs: [{ key: 'ticket', title: 'Ticket', format: 'json', schema: { type: 'object', required: ['subject'] } }],
          gates: [{ stage: 'review', stageTitle: 'Review', type: 'approval', description: 'A person checks the tags.' }],
        },
      ],
      hosts: ['api.acme.test'],
      sendsDataTo: 'Sends data to: api.acme.test',
      secrets: [{ name: 'CRM_TOKEN', description: 'Your CRM API token', providedBy: 'consumer', hosts: ['api.acme.test'] }],
    },
    versions: [
      { version: '1.2.0', state: 'published', notes: 'Adds **urgency**.', publishedAt: '2026-12-01T10:00:00Z' },
      { version: '1.1.0', state: 'withdrawn', notes: null, publishedAt: '2026-11-01T10:00:00Z' },
    ],
    ...extra,
  }
  marketDb.listings.push(listing)
  return listing
}

const RESERVED = new Set(['sdlc', 'coach', 'careers', 'studio', 'forecasting', 'markets', 'tevrin', 'engine', 'official', 'admin', 'api', 'auth', 'new'])
const slugOk = (slug: string) => /^[a-z][a-z0-9-]{2,39}$/.test(slug) && !slug.includes('--') && !slug.endsWith('-')
const semver = /^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/
const compare = (a: string, b: string) => {
  const x = a.split('.').map(Number)
  const y = b.split('.').map(Number)
  return (x[0] ?? 0) - (y[0] ?? 0) || (x[1] ?? 0) - (y[1] ?? 0) || (x[2] ?? 0) - (y[2] ?? 0)
}

const isOwner = (level: string) => level === 'owner' || level === 'admin'

function stateOf(pack: StoredUserPack): Publishing {
  let state = marketDb.publishing.get(pack.id)
  if (!state) {
    state = {
      versions: [],
      invites: [],
      publishedAt: null,
      listing: {
        packId: pack.id,
        slug: pack.slug,
        exists: false,
        visibility: 'private',
        status: 'listed',
        summary: '',
        description: '',
        tags: [],
        updatedAt: null,
        version: 0,
        latestVersion: null,
        detail: null,
      },
    }
    marketDb.publishing.set(pack.id, state)
  }
  return state
}

/** Seeds a user pack's publishing state (e.g. already published, or withdrawn). */
export function seedPublishing(pack: StoredUserPack, change: (state: Publishing) => void): Publishing {
  const state = stateOf(pack)
  change(state)
  return state
}

/** What the listing shows, derived from the pack's pipelines (the mocks don't compile; inputs and gates are empty). */
function derivedDetail(pack: StoredUserPack, slug: string): Schemas['PackListingDetailDto'] {
  return {
    scope: `pack:${slug}`,
    pipelines: pack.pipelines.map((p) => ({ id: `${slug}.${p.key}`, key: p.key, title: p.title, inputs: [], gates: [] })),
    hosts: [],
    sendsDataTo: null,
    secrets: pack.secrets.map((s) => ({ name: s.name, description: s.description, providedBy: s.providedBy, hosts: s.confirmedHosts })),
  }
}

/** The pack of an Owner's publishing write (403 for anyone else). */
function ownerPack(id: unknown, request: Request) {
  const r = packAccess(id, request, true)
  if (r instanceof Response) {
    return r
  }
  return isOwner(r.a.level) ? r : problem(403, 'FORBIDDEN', 'Only project Owners publish.')
}

const now = () => new Date().toISOString()

export const marketplaceHandlers = [
  // FR-485: browse.
  http.get('*/api/marketplace', ({ request }) => {
    if (!currentUser()) {
      return problem(401, 'UNAUTHENTICATED', 'Sign in to continue.')
    }
    const url = new URL(request.url)
    marketDb.requests.push(url)
    const q = url.searchParams
    const search = (q.get('search') ?? '').trim().toLowerCase()
    const filter = q.get('filter')
    const tag = q.get('tag')
    const page = Number(q.get('page') ?? '1')
    const limit = Number(q.get('limit') ?? '20')
    const items = marketDb.listings
      .filter((l) => l.status === 'listed' && maySee(l))
      .map((l) => l.listing)
      .filter((l) => !search || [l.title, l.summary, ...l.tags].some((t) => t.toLowerCase().includes(search)))
      .filter((l) => !filter || (filter === 'official' ? l.official : filter === 'public' ? l.visibility === 'public' : l.seenAs === 'invited'))
      .filter((l) => !tag || l.tags.includes(tag))
    return HttpResponse.json<Schemas['PagedResultOfMarketplaceListingDto']>({
      items: items.slice((page - 1) * limit, page * limit),
      page,
      limit,
      total: items.length,
    })
  }),
  // FR-480, FR-485: a listing's page (404 when the caller may not see it).
  http.get('*/api/marketplace/:slug', ({ params }) => {
    const found = marketDb.listings.find((l) => l.listing.slug === params.slug && maySee(l))
    return found ? HttpResponse.json<ListingDetail>(found) : problem(404, 'NOT_FOUND', 'The listing was not found.')
  }),

  // FR-479: versions.
  http.get('*/api/engine-projects/:id/pack/versions', ({ request, params }) => {
    const r = packAccess(params.id, request, false)
    return r instanceof Response ? r : HttpResponse.json<Schemas['PackVersionDto'][]>(stateOf(r.pack).versions)
  }),
  http.post('*/api/engine-projects/:id/pack/versions', async ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const body = (await record(request)) as Schemas['PublishPackVersionRequest']
    const state = stateOf(r.pack)
    const slug = (body.slug ?? '').trim()
    if (r.pack.slug === null) {
      if (!slugOk(slug)) {
        return validation({ slug: ['A slug is 3–40 lower-case letters, digits and single hyphens, starting with a letter.'] })
      }
      const taken = userPacksDb.packs.some((p) => p.id !== r.pack.id && p.slug === slug) || marketDb.listings.some((l) => l.listing.slug === slug)
      if (RESERVED.has(slug) || taken) {
        return problem(409, 'PACK_SLUG_TAKEN', 'The slug is taken or reserved.')
      }
    } else if (slug !== '' && slug !== r.pack.slug) {
      return validation({ slug: ["The slug can't change after the first publish."] })
    }
    const version = (body.version ?? '').trim()
    if (!semver.test(version)) {
      return problem(400, 'VERSION_INVALID', 'The version is not x.y.z.')
    }
    if (state.versions.some((v) => compare(version, v.version) <= 0)) {
      return problem(409, 'VERSION_NOT_GREATER', 'The version is not greater than every published version.')
    }
    if (r.pack.diagnostics.length > 0) {
      return problem(409, 'PACK_INVALID', 'The pack has validation errors.', { details: r.pack.diagnostics })
    }
    if (state.publishedAt === r.pack.version) {
      return problem(409, 'CONFLICT', 'Nothing changed since the latest published version.')
    }
    r.pack.slug = r.pack.slug ?? slug
    const user = currentUser()
    const published: Schemas['PackVersionDto'] = {
      id: nextId(),
      version,
      state: 'published',
      contentHash: `sha256:${String(r.pack.version)}`,
      notes: body.notes ?? null,
      publishedBy: user?.id ?? null,
      publishedByName: user?.name ?? null,
      publishedAt: now(),
    }
    state.versions = [published, ...state.versions]
    state.publishedAt = r.pack.version
    state.listing = {
      ...state.listing,
      slug: r.pack.slug,
      exists: true,
      version: state.listing.version + 1,
      updatedAt: now(),
      latestVersion: version,
      detail: derivedDetail(r.pack, r.pack.slug),
    }
    return HttpResponse.json<Schemas['PackVersionDto']>(published, { status: 201 })
  }),
  http.post('*/api/engine-projects/:id/pack/versions/:version/withdraw', ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const found = stateOf(r.pack).versions.find((v) => v.version === params.version)
    if (!found) {
      return problem(404, 'NOT_FOUND', 'The version was not found.')
    }
    if (found.state !== 'published') {
      return problem(409, 'CONFLICT', 'The version is already withdrawn.')
    }
    found.state = 'withdrawn'
    return HttpResponse.json<Schemas['PackVersionDto']>(found)
  }),

  // FR-481: withdraw and restore the pack.
  http.post('*/api/engine-projects/:id/pack/:action', ({ request, params }) => {
    if (params.action !== 'withdraw' && params.action !== 'restore') {
      return undefined
    }
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const state = stateOf(r.pack)
    const withdrawn = state.listing.status === 'withdrawn'
    if (r.pack.slug === null || (params.action === 'withdraw') === withdrawn) {
      return problem(409, 'CONFLICT', 'The listing is not in a state that allows that.')
    }
    state.listing = {
      ...state.listing,
      status: params.action === 'withdraw' ? 'withdrawn' : 'unlisted',
      version: state.listing.version + 1,
      updatedAt: now(),
    }
    return HttpResponse.json<Schemas['PackListingDto']>(state.listing)
  }),

  // FR-480: the listing.
  http.get('*/api/engine-projects/:id/pack/listing', ({ request, params }) => {
    const r = packAccess(params.id, request, false)
    if (r instanceof Response) {
      return r
    }
    // FR-625, D-1.1.0-42: a project copy of an official pack has no listing.
    if (r.pack.source !== 'own') {
      return problem(409, 'PACK_NOT_PUBLISHABLE', 'The pack is a copy that may not be published.')
    }
    return HttpResponse.json<Schemas['PackListingDto']>({ ...stateOf(r.pack).listing, slug: r.pack.slug })
  }),
  http.put('*/api/engine-projects/:id/pack/listing', async ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const body = (await record(request)) as Schemas['UpdatePackListingRequest']
    const state = stateOf(r.pack)
    if (body.version !== null && body.version !== state.listing.version) {
      return problem(409, 'CONFLICT', 'The listing changed. Reload it.')
    }
    if (state.listing.status === 'withdrawn') {
      return problem(409, 'CONFLICT', 'Restore the pack first.')
    }
    const errors: Record<string, string[]> = {}
    if (body.status === 'withdrawn' || body.status === null) {
      errors.status = ['Choose listed or unlisted.']
    }
    if ((body.summary ?? '').length > 160) {
      errors.summary = ['Use at most 160 characters.']
    }
    if ((body.tags ?? []).length > 5) {
      errors.tags = ['Use at most 5 tags.']
    }
    if (Object.keys(errors).length > 0) {
      return validation(errors)
    }
    state.listing = {
      ...state.listing,
      exists: true,
      visibility: body.visibility ?? state.listing.visibility,
      status: body.status ?? state.listing.status,
      summary: body.summary ?? '',
      description: body.description ?? '',
      tags: body.tags ?? [],
      version: state.listing.version + 1,
      updatedAt: now(),
    }
    return HttpResponse.json<Schemas['PackListingDto']>({ ...state.listing, slug: r.pack.slug })
  }),

  // FR-482: the invite list (Owners only).
  http.get('*/api/engine-projects/:id/pack/invites', ({ request, params }) => {
    const r = packAccess(params.id, request, false)
    if (r instanceof Response) {
      return r
    }
    return isOwner(r.a.level) ? HttpResponse.json<Schemas['PackInviteDto'][]>(stateOf(r.pack).invites) : problem(403, 'FORBIDDEN', 'Only project Owners see the invite list.')
  }),
  http.post('*/api/engine-projects/:id/pack/invites', async ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const body = (await record(request)) as Schemas['AddPackInvitesRequest']
    const emails = (body.emails ?? []).map((e) => e.trim())
    if (emails.length === 0 || emails.length > 200 || emails.some((e) => !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(e))) {
      return validation({ emails: ['Give 1–200 email addresses.'] })
    }
    const state = stateOf(r.pack)
    const added = emails.filter((e, i) => !state.invites.some((x) => x.email.toLowerCase() === e.toLowerCase()) && emails.findIndex((y) => y.toLowerCase() === e.toLowerCase()) === i)
    if (state.invites.length + added.length > 200) {
      return problem(409, 'LIMIT_EXCEEDED', 'The invite list is at its limit of 200.', { reason: 'invites' })
    }
    const user = currentUser()
    state.invites = [
      ...state.invites,
      ...added.map((email) => ({ email, addedAt: now(), addedBy: user?.id ?? null, addedByName: user?.name ?? null })),
    ]
    return HttpResponse.json<Schemas['PackInviteDto'][]>(state.invites)
  }),
  http.delete('*/api/engine-projects/:id/pack/invites/:email', ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const state = stateOf(r.pack)
    const email = String(params.email).toLowerCase()
    if (!state.invites.some((i) => i.email.toLowerCase() === email)) {
      return problem(404, 'NOT_FOUND', 'The address is not invited.')
    }
    state.invites = state.invites.filter((i) => i.email.toLowerCase() !== email)
    return new HttpResponse(null, { status: 204 })
  }),
]
