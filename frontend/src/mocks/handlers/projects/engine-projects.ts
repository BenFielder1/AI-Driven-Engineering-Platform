import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../../api/client'
import type { ProjectRole } from '../../../lib/permissions'
import { antiforgeryFailure, currentUser, nextId, unauthenticated } from '../auth'
import { problem } from '../problem'
import { createUserPack } from '../user-pack-store'
import { record, validation } from './access'
import { projectDto, seedProject, slugify } from './model'
import type { StoredProject } from './store'

type Pack = Schemas['ProjectPackDto']

/**
 * FR-440, §5 `packs`: the official packs the M86 migration seeds (same ids, slugs and titles), the only packs an engine
 * project can be created from until PR 3.
 */
export const officialPackRows: readonly Pack[] = [
  { id: '0193c0de-0001-7000-8000-000000000001', kind: 'official', slug: 'coach', title: 'Impulse coaching' },
  { id: '0193c0de-0001-7000-8000-000000000002', kind: 'official', slug: 'careers', title: 'Job applications' },
  { id: '0193c0de-0001-7000-8000-000000000003', kind: 'official', slug: 'studio', title: 'Content studio' },
  { id: '0193c0de-0001-7000-8000-000000000004', kind: 'official', slug: 'forecasting', title: 'Forecasting desk' },
  { id: '0193c0de-0001-7000-8000-000000000005', kind: 'official', slug: 'markets', title: 'Market research desk' },
]

export const officialPack = (slug: string): Pack | undefined => officialPackRows.find((p) => p.slug === slug)

/** FR-441, FR-451: the pipelines each official pack registers (the backend definitions' ids and titles). */
const officialPackPipelines: Record<string, Schemas['PackPipelineDto'][]> = {
  coach: [{ id: 'impulse-coach', title: 'Impulse coaching' }],
  careers: [
    { id: 'job-application', title: 'Job application' },
    { id: 'job-digest', title: 'Job applications digest' },
  ],
  studio: [{ id: 'content-studio', title: 'Content studio' }],
  forecasting: [
    { id: 'forecast', title: 'Forecast' },
    { id: 'forecast-calibration', title: 'Forecast calibration' },
  ],
  markets: [{ id: 'market-research', title: 'Market research' }],
}

/** `GET /api/packs?kind=official` as the backend serves it: ordered by title, each with its pipelines. */
export function officialPackCatalog(): Schemas['PackSummaryDto'][] {
  return [...officialPackRows]
    .sort((a, b) => a.title.localeCompare(b.title))
    .map((p) => ({ id: p.id, slug: p.slug ?? '', title: p.title, pipelines: officialPackPipelines[p.slug ?? ''] ?? [] }))
}

/** EngineProjectRules: name 1–100 characters (as PATCH), description up to 2,000, pack id up to 100. */
const NAME_MAX = 100
const DESCRIPTION_MAX = 2000

/**
 * Seeds an engine project (FR-441) bound to an official pack (default `coach`): no idea, no repository, no SDLC run.
 * `members` defaults to the signed-in user as Owner, as `seedProject`.
 */
export function seedEngineProject(
  overrides: Partial<Omit<StoredProject, 'members' | 'kind' | 'pack'>> & {
    packId?: string
    members?: { userId: string; role: ProjectRole }[]
  } = {},
): StoredProject {
  const { packId = 'coach', ...rest } = overrides
  const pack = officialPack(packId)
  if (!pack) {
    throw new Error(`Unknown official pack ${packId}`)
  }
  const name = rest.name ?? `${pack.title} project`
  return seedProject({ idea: '', stackPacks: [], slug: slugify(name), ...rest, name, kind: 'engine', pack })
}

export const engineProjectHandlers = [
  // FR-441, FR-451: the pack catalogue (any signed-in user). `kind=user` lists nothing until PR 3.
  http.get('*/api/packs', ({ request }) => {
    if (!currentUser()) {
      return unauthenticated()
    }
    const kind = new URL(request.url).searchParams.get('kind') ?? 'official'
    if (kind !== 'official' && kind !== 'user') {
      return validation({ kind: ['kind must be user or official.'] })
    }
    return HttpResponse.json<Schemas['PackSummaryDto'][]>(kind === 'user' ? [] : officialPackCatalog())
  }),
  // FR-441: create an engine project: from an official pack, or (PR 3) blank or for an import, with an empty user pack.
  http.post('*/api/engine-projects', async ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const body = (await record(request)) as Schemas['CreateEngineProjectRequest'] | null
    const name = body?.name.trim() ?? ''
    const description = body?.description?.trim() ?? ''
    const errors: Record<string, string[]> = {}
    if (!name) {
      errors.name = ['A project name is required.']
    } else if (name.length > NAME_MAX) {
      errors.name = [`Use at most ${String(NAME_MAX)} characters.`]
    }
    if (description.length > DESCRIPTION_MAX) {
      errors.description = [`Use at most ${String(DESCRIPTION_MAX)} characters.`]
    }
    const type = body?.source.type
    if (type !== 'official' && type !== 'blank' && type !== 'import') {
      errors['source.type'] = ['Choose blank, official or import.']
    } else if (type === 'official' && !body?.source.packId?.trim()) {
      errors['source.packId'] = ['Choose an official pack.']
    }
    if (Object.keys(errors).length > 0) {
      return validation(errors)
    }
    const now = new Date().toISOString()
    if (type !== 'official') {
      // FR-452: a blank or imported project owns a user pack titled after it (no slug until published).
      const pack = { id: nextId(), kind: 'user' as const, slug: null, title: name }
      const project = seedProject({
        idea: '',
        stackPacks: [],
        slug: slugify(name),
        name,
        description: description || null,
        kind: 'engine',
        pack,
        createdAt: now,
        updatedAt: now,
        members: [{ userId: user.id, role: 'owner' }],
      })
      createUserPack(project.id, { id: pack.id, title: name })
      return HttpResponse.json<Schemas['ProjectDto']>(projectDto(project, user.id), { status: 201 })
    }
    const packId = body?.source.packId?.trim() ?? ''
    if (!officialPack(packId)) {
      return problem(404, 'NOT_FOUND', 'The pack was not found.')
    }
    const project = seedEngineProject({
      name,
      description: description || null,
      packId,
      createdAt: now,
      updatedAt: now,
      members: [{ userId: user.id, role: 'owner' }],
    })
    return HttpResponse.json<Schemas['ProjectDto']>(projectDto(project, user.id), { status: 201 })
  }),
]
