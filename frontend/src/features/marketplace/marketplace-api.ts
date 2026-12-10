import { keepPreviousData, useQuery } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import type { paths } from '../../api/generated/schema'
import { unwrap } from '../projects/projects-api'

export type MarketplaceListing = Schemas['MarketplaceListingDto']
export type MarketplaceListingDetail = Schemas['MarketplaceListingDetailDto']
export type ListingDetail = Schemas['PackListingDetailDto']
export type ListingPipeline = Schemas['PackListingPipelineDto']
export type ListingSecret = Schemas['PackListingSecretDto']
export type SecretProvider = Schemas['PackSecretProvider']
export type MarketplaceQuery = NonNullable<paths['/api/marketplace']['get']['parameters']['query']>
export type MarketplaceFilter = NonNullable<MarketplaceQuery['filter']>

/** FR-485: listings per page (the API default). */
export const MARKETPLACE_PAGE_SIZE = 20

export const marketplaceKeys = {
  all: ['marketplace'] as const,
  list: (q: MarketplaceQuery) => [...marketplaceKeys.all, 'list', q] as const,
  detail: (slug: string) => [...marketplaceKeys.all, 'detail', slug] as const,
}

/** FR-485: the listings the user may see (§4.108), searched over title, summary and tags, filtered and paged. */
export function useMarketplace(query: MarketplaceQuery) {
  return useQuery({
    queryKey: marketplaceKeys.list(query),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/marketplace', { params: { query }, signal })),
    placeholderData: keepPreviousData,
  })
}

/** FR-480, FR-485: one listing's page. A listing the user may not see is 404 NOT_FOUND, as one that doesn't exist. */
export function useMarketplaceListing(slug: string) {
  return useQuery({
    queryKey: marketplaceKeys.detail(slug),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/marketplace/{slug}', { params: { path: { slug } }, signal })),
  })
}
