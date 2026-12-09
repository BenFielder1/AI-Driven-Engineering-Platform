import { EmptyState } from '../../components/shared/empty-state'
import { PageHeader } from '../../components/shared/page-header'
import { panelClass } from '../../components/shared/panel-class'
import { SkeletonPage } from '../../components/shared/skeletons'
import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState } from '../../components/ui/states'
import { MarkdownView } from '../../engine/markdown/markdown-view'
import { isApiError } from '../../lib/errors'
import { formatDateTime } from '../../lib/format'
import { Link } from '../../lib/navigation'
import { useDocumentTitle } from '../../lib/use-document-title'
import { cn } from '../../lib/utils'
import { ListingDetailView } from './listing-detail'
import { useMarketplaceListing, type MarketplaceListingDetail } from './marketplace-api'
import { seenAsLabels } from './marketplace-model'

function ListingNotFound() {
  useDocumentTitle('Workflow not found')
  return (
    <EmptyState
      variant="no_data"
      headingLevel={1}
      title="Workflow not found"
      description="It may have been withdrawn, or it's private and you haven't been invited with a verified email."
      action={
        <Link to="/marketplace" className={buttonClasses('secondary')}>
          Back to the marketplace
        </Link>
      }
      className="my-6"
    />
  )
}

/** FR-479, FR-485: the versions, highest first, each with its release notes. */
function VersionsSection({ listing }: { listing: MarketplaceListingDetail }) {
  return (
    <section aria-labelledby="listing-versions" className="flex flex-col gap-2">
      <h2 id="listing-versions" className="text-lg">
        Versions
      </h2>
      {listing.versions.length === 0 ? (
        <p className="text-sm text-muted-foreground">
          {!listing.listing.official
            ? 'No versions yet.'
            : listing.listing.latestVersion
              ? `An official pack: it ships with Tevrin ${listing.listing.latestVersion}.`
              : 'An official pack: it ships with Tevrin.'}
        </p>
      ) : (
        <ol aria-label="Versions" className="flex flex-col divide-y divide-border/60 rounded-lg border border-border">
          {listing.versions.map((v) => (
            <li key={v.version} className="flex flex-col gap-2 p-3">
              <div className="flex flex-wrap items-center gap-2 text-sm">
                <span className="font-medium">{v.version}</span>
                {v.state === 'withdrawn' && <Badge tone="warning">Withdrawn</Badge>}
                {v.publishedAt && (
                  <span className="text-muted-foreground">
                    Published <time dateTime={v.publishedAt}>{formatDateTime(v.publishedAt)}</time>
                  </span>
                )}
              </div>
              {v.notes ? (
                <MarkdownView content={v.notes} label={`Release notes for ${v.version}`} />
              ) : (
                <p className="text-sm text-muted-foreground">No release notes.</p>
              )}
            </li>
          ))}
        </ol>
      )}
    </section>
  )
}

/**
 * FR-485's "Use in an app" panel. Requesting access (FR-486) and the filled-in token and start-run requests arrive with
 * M102; until the API has them, the panel says so and shows the scope an app will ask for.
 */
function UseInAppPanel({ listing }: { listing: MarketplaceListingDetail }) {
  return (
    <section aria-labelledby="listing-use" className={cn(panelClass, 'flex flex-col gap-2 p-4')}>
      <h2 id="listing-use" className="text-lg">
        Use in an app
      </h2>
      {listing.status === 'unlisted' ? (
        <p className="text-sm">This workflow isn&apos;t accepting new apps.</p>
      ) : (
        <p className="text-sm">
          Requesting access for one of your apps isn&apos;t available yet. It arrives in a later Tevrin update, with the
          token and start-run requests filled in for the app you pick.
        </p>
      )}
      {listing.detail && (
        <p className="text-sm text-muted-foreground">
          Apps ask for the scope <code className="font-mono text-foreground">{listing.detail.scope}</code>.
        </p>
      )}
      <div>
        <Link to="/apps" className={buttonClasses('secondary')}>
          Your apps
        </Link>
      </div>
    </section>
  )
}

/**
 * /marketplace/{slug} (FR-480, FR-485, SPEC §7): a listing's page. Its summary, description (Markdown) and tags are the
 * publisher's; the rest is derived from the latest version: the pipelines with their public names, inputs' schemas and
 * gates, the scope, "Sends data to: …" and the secrets. Then the versions with notes and the Use in an app panel. A
 * listing the user may not see is "not found", as one that doesn't exist (§4.108).
 */
export function MarketplaceListingPage({ slug }: { slug: string }) {
  const listing = useMarketplaceListing(slug)

  if (listing.isPending) {
    return <SkeletonPage />
  }
  if (listing.isError) {
    if (isApiError(listing.error, 'NOT_FOUND')) {
      return <ListingNotFound />
    }
    return <ErrorState error={listing.error} onRetry={() => void listing.refetch()} title="The workflow couldn't load" />
  }
  const data = listing.data
  const { listing: summary } = data
  return (
    <div className="flex max-w-4xl flex-col gap-6">
      <PageHeader
        title={summary.title}
        description={summary.summary || undefined}
        actions={
          <>
            {summary.official && <Badge tone="info">Official</Badge>}
            <Badge tone="neutral">{summary.visibility === 'private' ? `Private · ${seenAsLabels[summary.seenAs]}` : 'Public'}</Badge>
          </>
        }
      />
      <p className="text-sm text-muted-foreground">
        By {summary.publisher ?? 'a deleted account'}
        {summary.latestVersion && <> · Latest version {summary.latestVersion}</>}
      </p>
      {summary.tags.length > 0 && (
        <ul aria-label="Tags" className="flex flex-wrap gap-2">
          {summary.tags.map((tag) => (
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
      {data.status === 'unlisted' && (
        <Alert tone="info" role="status" title="Unlisted">
          <p>It isn&apos;t shown in the marketplace and isn&apos;t accepting new apps. Apps that already have access keep it.</p>
        </Alert>
      )}
      {data.description && (
        <section aria-labelledby="listing-about" className="flex flex-col gap-2">
          <h2 id="listing-about" className="text-lg">
            About
          </h2>
          <MarkdownView content={data.description} label={`About ${summary.title}`} />
        </section>
      )}
      {data.detail ? (
        <ListingDetailView detail={data.detail} level={2} />
      ) : (
        <Alert tone="warning" role="status" title="Details unavailable">
          <p>The latest version&apos;s pipelines couldn&apos;t be read, so they aren&apos;t shown.</p>
        </Alert>
      )}
      <VersionsSection listing={data} />
      <UseInAppPanel listing={data} />
    </div>
  )
}
