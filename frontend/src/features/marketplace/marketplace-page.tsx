import { useEffect, useRef, useState } from 'react'

import { EmptyState } from '../../components/shared/empty-state'
import { PageHeader } from '../../components/shared/page-header'
import { panelClass } from '../../components/shared/panel-class'
import { SkeletonTable } from '../../components/shared/skeletons'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { Pagination } from '../../components/ui/pagination'
import { resultSummary } from '../../components/ui/result-summary'
import { SelectField } from '../../components/ui/select-field'
import { ErrorState } from '../../components/ui/states'
import { TextField } from '../../components/ui/text-field'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { oneOf, SEARCH_DEBOUNCE_MS } from '../projects/projects-search'
import { MARKETPLACE_PAGE_SIZE, useMarketplace, type MarketplaceListing } from './marketplace-api'
import {
  MARKETPLACE_EMPTY_COPY,
  marketplaceFilterLabels,
  marketplaceFilters,
  seenAsLabels,
  tagPattern,
  type MarketplaceSearch,
} from './marketplace-model'

/** One listing in the results: its title links to its page; its tags filter the results. */
function ListingCard({ listing }: { listing: MarketplaceListing }) {
  return (
    <li className={cn(panelClass, 'flex flex-col gap-2 p-4')}>
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="text-lg">
          <Link
            to="/marketplace/$slug"
            params={{ slug: listing.slug }}
            className="break-words text-primary underline-offset-4 hover:underline"
          >
            {listing.title}
          </Link>
        </h2>
        {listing.official && <Badge tone="info">Official</Badge>}
        {listing.visibility === 'private' && <Badge tone="neutral">Private · {seenAsLabels[listing.seenAs]}</Badge>}
      </div>
      {listing.summary && <p className="text-sm">{listing.summary}</p>}
      <p className="text-sm text-muted-foreground">
        By {listing.publisher ?? 'a deleted account'}
        {listing.latestVersion && <> · Version {listing.latestVersion}</>}
      </p>
      {listing.tags.length > 0 && (
        <ul aria-label={`Tags of ${listing.title}`} className="flex flex-wrap gap-2">
          {listing.tags.map((tag) => (
            <li key={tag}>
              <Link
                to="/marketplace"
                search={{ tag }}
                className="rounded-md border border-border px-2 py-0.5 text-xs text-muted-foreground hover:border-primary hover:text-primary"
                aria-label={`Show workflows tagged ${tag}`}
              >
                {tag}
              </Link>
            </li>
          ))}
        </ul>
      )}
    </li>
  )
}

/** A text filter that applies itself after a pause, and on submit, as the engine projects list does. */
function useDebounced(urlValue: string, apply: (value: string) => void) {
  const [text, setText] = useState(urlValue)
  const [lastUrl, setLastUrl] = useState(urlValue)
  if (urlValue !== lastUrl) {
    setLastUrl(urlValue)
    setText(urlValue)
  }
  const applyRef = useRef(apply)
  useEffect(() => {
    applyRef.current = apply
  })
  useEffect(() => {
    if (text.trim() === urlValue) {
      return undefined
    }
    const timer = setTimeout(() => {
      applyRef.current(text.trim())
    }, SEARCH_DEBOUNCE_MS)
    return () => {
      clearTimeout(timer)
    }
  }, [text, urlValue])
  return [text, setText] as const
}

const tagProblem = (tag: string) =>
  tag === '' || tagPattern.test(tag.toLowerCase()) ? undefined : 'A tag is up to 30 lower-case letters, digits and hyphens.'

function MarketplaceFilters({ search, onChange }: { search: MarketplaceSearch; onChange: (patch: Partial<MarketplaceSearch>) => void }) {
  const [text, setText] = useDebounced(search.search ?? '', (v) => {
    onChange({ search: v || undefined })
  })
  const [tag, setTag] = useDebounced(search.tag ?? '', (v) => {
    if (!tagProblem(v)) {
      onChange({ tag: v.toLowerCase() || undefined })
    }
  })
  return (
    <form
      role="search"
      aria-label="Search the marketplace"
      onSubmit={(e) => {
        e.preventDefault()
        onChange({ search: text.trim() || undefined, ...(tagProblem(tag.trim()) ? {} : { tag: tag.trim().toLowerCase() || undefined }) })
      }}
      className={cn(panelClass, 'mb-5 grid grid-cols-1 gap-3 p-4 sm:grid-cols-3')}
    >
      <TextField
        id="marketplace-search"
        label="Search"
        hint="Title, summary or tag"
        type="search"
        value={text}
        maxLength={200}
        onChange={(e) => {
          setText(e.target.value)
        }}
      />
      <SelectField
        id="marketplace-filter"
        label="Show"
        hint="Which listings"
        value={search.filter ?? ''}
        onChange={(e) => {
          onChange({ filter: oneOf(marketplaceFilters, e.target.value) })
        }}
      >
        <option value="">All workflows</option>
        {marketplaceFilters.map((f) => (
          <option key={f} value={f}>
            {marketplaceFilterLabels[f]}
          </option>
        ))}
      </SelectField>
      <TextField
        id="marketplace-tag"
        label="Tag"
        hint="One tag, such as crm"
        type="search"
        value={tag}
        maxLength={30}
        autoComplete="off"
        error={tagProblem(tag.trim())}
        onChange={(e) => {
          setTag(e.target.value)
        }}
      />
    </form>
  )
}

/**
 * /marketplace (FR-485, SPEC §7): the listings the user may see (§4.108), searched over title, summary and tags, with
 * the official / public / private-invited filter, a tag filter and paging, all kept in the URL. Each result's title is
 * a link to its page; its tags are links that filter by that tag.
 */
export function MarketplacePage({ search, onSearchChange }: { search: MarketplaceSearch; onSearchChange: (next: MarketplaceSearch) => void }) {
  const page = search.page ?? 1
  const listings = useMarketplace({
    page,
    limit: MARKETPLACE_PAGE_SIZE,
    ...(search.search ? { search: search.search } : {}),
    ...(search.filter ? { filter: search.filter } : {}),
    ...(search.tag ? { tag: search.tag } : {}),
  })
  const filtered = Boolean(search.search ?? search.filter ?? search.tag)
  const update = (patch: Partial<MarketplaceSearch>) => {
    onSearchChange({ ...search, ...patch, page: undefined })
  }

  return (
    <>
      <PageHeader
        title="Marketplace"
        description="Workflows published by Tevrin and by other people, which your apps can use through the consumer API."
        className="mb-6"
      />
      <MarketplaceFilters search={search} onChange={update} />

      {listings.isPending && <SkeletonTable />}
      {listings.isError && <ErrorState error={listings.error} onRetry={() => void listings.refetch()} title="The marketplace couldn't load" />}
      {listings.isSuccess && listings.data.items.length === 0 && (
        <EmptyState
          variant="no_data"
          title={MARKETPLACE_EMPTY_COPY}
          description={filtered ? 'Try other words, or clear the filters.' : 'Nothing is published that you can see yet.'}
          action={
            filtered ? (
              <Button
                variant="secondary"
                onClick={() => {
                  onSearchChange({})
                }}
              >
                Clear filters
              </Button>
            ) : undefined
          }
        />
      )}
      {listings.isSuccess && listings.data.items.length > 0 && (
        <>
          <p role="status" aria-live="polite" className="mb-3 text-sm text-muted-foreground">
            {resultSummary(listings.data.page, listings.data.limit, listings.data.items.length, listings.data.total, 'workflow')}
            {search.tag && ` tagged ${search.tag}`}
          </p>
          <ul aria-label="Workflows" aria-busy={listings.isPlaceholderData} className="flex flex-col gap-3">
            {listings.data.items.map((l) => (
              <ListingCard key={l.packId} listing={l} />
            ))}
          </ul>
          <Pagination
            page={listings.data.page}
            pageCount={Math.ceil(listings.data.total / listings.data.limit)}
            onPage={(next) => {
              onSearchChange({ ...search, page: next > 1 ? next : undefined })
            }}
          />
        </>
      )}
    </>
  )
}
