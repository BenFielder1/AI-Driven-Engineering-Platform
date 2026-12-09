import { toast } from 'sonner'

import { panelClass } from '../../components/shared/panel-class'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { errorMessage } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { listingStatusLabels } from '../marketplace/marketplace-model'
import { useOfficialPackListings, useSetOfficialPackListed } from './admin-api'

/**
 * Admin → Integrations → Official packs in the marketplace (FR-484): each official pack's listing on this instance. An
 * admin unlists one that can't work here (for example `markets` with no Alpaca keys) and lists it again later.
 */
export function AdminOfficialPacksPanel() {
  const packs = useOfficialPackListings()
  const setListed = useSetOfficialPackListed()
  let body
  if (packs.isPending) {
    body = <LoadingState label="Loading the official packs…" />
  } else if (packs.isError) {
    body = <ErrorState error={packs.error} title="The official packs couldn't load" onRetry={() => void packs.refetch()} />
  } else {
    body = (
      <ul aria-label="Official packs" className="flex flex-col divide-y divide-border/60 rounded-lg border border-border">
        {packs.data.map((p) => {
          const listed = p.status === 'listed'
          return (
            <li key={p.slug} className="flex flex-wrap items-center justify-between gap-2 p-3 text-sm">
              <div className="flex flex-wrap items-center gap-2">
                <Link to="/marketplace/$slug" params={{ slug: p.slug }} className="font-medium text-primary underline-offset-4 hover:underline">
                  {p.title}
                </Link>
                <Badge tone={listed ? 'success' : 'warning'}>{listingStatusLabels[p.status]}</Badge>
                <span className="text-muted-foreground">Version {p.version}</span>
              </div>
              <Button
                variant="secondary"
                aria-label={`${listed ? 'Unlist' : 'List'} ${p.title}`}
                pending={setListed.isPending && setListed.variables.slug === p.slug}
                pendingLabel={listed ? 'Unlisting…' : 'Listing…'}
                onClick={() => {
                  setListed.mutate(
                    { slug: p.slug, listed: !listed },
                    {
                      onSuccess: () => toast.success(listed ? `${p.title} unlisted.` : `${p.title} listed.`),
                      onError: (error) => toast.error(errorMessage(error, 'officialPackListing')),
                    },
                  )
                }}
              >
                {listed ? 'Unlist' : 'List'}
              </Button>
            </li>
          )
        })}
      </ul>
    )
  }
  return (
    <section aria-labelledby="admin-official-packs-title" className={cn(panelClass, 'flex flex-col gap-3 p-5')}>
      <h3 id="admin-official-packs-title" className="text-lg">
        Official packs in the marketplace
      </h3>
      <p className="text-sm text-muted-foreground">
        Unlist a pack this instance can&apos;t run, for example one whose market data keys aren&apos;t set. Apps that already have
        access keep it.
      </p>
      {body}
    </section>
  )
}
