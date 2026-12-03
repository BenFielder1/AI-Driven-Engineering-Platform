import { oneOf } from '../../projects/projects-search'

/** FR-445: where an engine project's pack comes from: the user's own pack (PR 3) or an official one. */
export const packSources = ['own', 'official'] as const
export type PackSource = (typeof packSources)[number]

export const packSourceLabels: Record<PackSource, string> = { own: 'Own pack', official: 'Official pack' }

export const engineSortBys = ['updated', 'created', 'name'] as const
export type EngineSortBy = (typeof engineSortBys)[number]

/** /engine search params (FR-445). Defaults are omitted from the URL. */
export interface EngineProjectsSearch {
  search?: string
  /** The pack-source filter: own (user) or official packs. */
  source?: PackSource
  sortBy?: EngineSortBy
  sortOrder?: 'asc' | 'desc'
  page?: number
}

/** Parses untrusted URL search params into EngineProjectsSearch (invalid values are dropped). */
export function parseEngineProjectsSearch(search: Record<string, unknown>): EngineProjectsSearch {
  const text = typeof search.search === 'string' ? search.search.trim().slice(0, 200) : ''
  const page = typeof search.page === 'number' ? search.page : Number(search.page)
  return {
    search: text || undefined,
    source: oneOf(packSources, search.source),
    sortBy: oneOf(engineSortBys, search.sortBy),
    sortOrder: oneOf(['asc', 'desc'] as const, search.sortOrder),
    page: Number.isInteger(page) && page > 1 ? page : undefined,
  }
}

/** The pack-source of a pack kind (`user` packs are the user's own). */
export const sourceOfPackKind = (kind: 'user' | 'official' | undefined): PackSource | undefined =>
  kind === 'user' ? 'own' : kind === 'official' ? 'official' : undefined
