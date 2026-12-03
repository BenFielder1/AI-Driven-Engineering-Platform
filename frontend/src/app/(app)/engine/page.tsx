'use client'

import { EngineProjectsListPage } from '../../../features/engine-projects/list/engine-projects-list-page'
import { parseEngineProjectsSearch } from '../../../features/engine-projects/list/engine-projects-search'
import { useSearch, useSetSearch } from '../../../lib/navigation'

/** /engine (FR-445): search, the pack-source filter, sort and page live in the URL; changes replace the history entry. */
export default function EngineProjectsRoute() {
  const search = useSearch(parseEngineProjectsSearch)
  const setSearch = useSetSearch()
  return (
    <EngineProjectsListPage
      search={search}
      onSearchChange={(next) => {
        void setSearch(next, { replace: true })
      }}
    />
  )
}
