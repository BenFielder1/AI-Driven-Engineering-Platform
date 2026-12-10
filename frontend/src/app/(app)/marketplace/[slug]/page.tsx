'use client'

import { MarketplaceListingPage } from '../../../../features/marketplace/marketplace-listing-page'
import { useParams } from '../../../../lib/navigation'

/** /marketplace/:slug (FR-480, FR-485): a listing's page. */
export default function MarketplaceListingRoute() {
  const { slug } = useParams<{ slug: string }>()
  return <MarketplaceListingPage key={slug} slug={slug} />
}
