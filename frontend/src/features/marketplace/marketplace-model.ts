import type { Schemas } from '../../api/client'
import { oneOf } from '../projects/projects-search'
import type { MarketplaceFilter, SecretProvider } from './marketplace-api'

/** FR-485: the browse filters the API takes (`filter`). */
export const marketplaceFilters = ['official', 'public', 'private_invited'] as const satisfies readonly MarketplaceFilter[]

export const marketplaceFilterLabels: Record<MarketplaceFilter, string> = {
  official: 'Official',
  public: 'Public',
  private_invited: 'Private (invited)',
}

/** SPEC §7: the empty state of /marketplace. */
export const MARKETPLACE_EMPTY_COPY = 'No workflows match'

/** FR-480: a tag is 1–30 lower-case letters, digits and hyphens. */
export const tagPattern = /^[a-z0-9-]{1,30}$/

/** /marketplace search params (FR-485). Defaults are left out of the URL. */
export interface MarketplaceSearch {
  search?: string
  filter?: MarketplaceFilter
  tag?: string
  page?: number
}

/** Parses untrusted URL search params into MarketplaceSearch (invalid values are dropped). */
export function parseMarketplaceSearch(search: Record<string, unknown>): MarketplaceSearch {
  const text = typeof search.search === 'string' ? search.search.trim().slice(0, 200) : ''
  const tag = typeof search.tag === 'string' ? search.tag.trim().toLowerCase() : ''
  const page = typeof search.page === 'number' ? search.page : Number(search.page)
  return {
    search: text || undefined,
    filter: oneOf(marketplaceFilters, search.filter),
    tag: tagPattern.test(tag) ? tag : undefined,
    page: Number.isInteger(page) && page > 1 ? page : undefined,
  }
}

/** §4.108: why the viewer sees a listing, as a short label (`Hidden` never reaches the page: it is 404). */
export const seenAsLabels: Record<Schemas['ListingSight'], string> = {
  Hidden: 'Hidden',
  Public: 'Public',
  Member: 'Your project',
  Invited: 'Invited',
  Admin: 'Admin view',
}

/** FR-522: who provides a secret's value, as the marketplace (the consumer's side) says it. */
export const consumerProviderLabels: Record<SecretProvider, string> = {
  publisher: 'The publisher provides it',
  either: 'Your app may give its own; otherwise the publisher’s is used',
  consumer: 'Your app must give its own',
}

/** FR-522: who provides a secret's value, as the publisher's pages say it (option labels and hints). */
export const publisherProviderOptions: readonly { value: SecretProvider; label: string; description: string }[] = [
  { value: 'publisher', label: 'Publisher', description: 'Your value is used for every run.' },
  { value: 'either', label: 'Either', description: 'An app’s own value is used when it gives one; otherwise yours.' },
  {
    value: 'consumer',
    label: 'Consumer',
    description: 'Each app must give its own value. Yours is used only for runs in this engine project.',
  },
]

export const publisherProviderLabels: Record<SecretProvider, string> = {
  publisher: 'Publisher',
  either: 'Either',
  consumer: 'Consumer',
}

/** FR-480: a listing's status, as a label. */
export const listingStatusLabels: Record<Schemas['PackListingStatus'], string> = {
  listed: 'Listed',
  unlisted: 'Unlisted',
  withdrawn: 'Withdrawn',
}

export const listingVisibilityLabels: Record<Schemas['PackListingVisibility'], string> = {
  public: 'Public',
  private: 'Private',
}
