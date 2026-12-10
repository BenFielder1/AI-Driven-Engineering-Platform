'use client'

import { MarketplacePage } from '../../../features/marketplace/marketplace-page'
import { parseMarketplaceSearch } from '../../../features/marketplace/marketplace-model'
import { useSearch, useSetSearch } from '../../../lib/navigation'

/** /marketplace (FR-485): search, the filter, the tag and the page live in the URL; changes replace the history entry. */
export default function MarketplaceRoute() {
  const search = useSearch(parseMarketplaceSearch)
  const setSearch = useSetSearch()
  return (
    <MarketplacePage
      search={search}
      onSearchChange={(next) => {
        void setSearch(next, { replace: true })
      }}
    />
  )
}
