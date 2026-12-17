import { DataTable, type DataTableColumn } from '../../components/shared/data-table'
import { SkeletonTable } from '../../components/shared/skeletons'
import { StatusBadge } from '../../components/shared/status-badge'
import { Button } from '../../components/ui/button'
import { EmptyState, ErrorState } from '../../components/ui/states'
import { formatNumber } from '../../lib/format'
import { deliveryStatusLabels, deliveryStatusTones } from './webhook-model'
import { useAppWebhookDeliveries, type AppWebhookDelivery } from './webhooks-api'
import { DateTime } from '../../components/shared/date-time'

const when = (value: string | null, none: string) =>
  value ? <DateTime iso={value} /> : <span className="text-muted-foreground">{none}</span>

/** The last answer: the HTTP status and, when there is one, the error (a timeout, a blocked address, superseded). */
function lastResponse(d: AppWebhookDelivery) {
  if (d.lastStatusCode === null && d.lastError === null) {
    return <span className="text-muted-foreground">None yet</span>
  }
  return (
    <span className="flex flex-col gap-0.5 whitespace-normal">
      {d.lastStatusCode !== null && <span>HTTP {String(d.lastStatusCode)}</span>}
      {d.lastError !== null && <span className="break-words text-muted-foreground">{d.lastError}</span>}
    </span>
  )
}

const columns: DataTableColumn<AppWebhookDelivery>[] = [
  { key: 'event', header: 'Event', primary: true, cell: (d) => <code className="font-mono">{d.eventType}</code> },
  {
    key: 'status',
    header: 'Status',
    cell: (d) => <StatusBadge tone={deliveryStatusTones[d.status]}>{deliveryStatusLabels[d.status]}</StatusBadge>,
  },
  { key: 'attempts', header: 'Attempts', numeric: true, cell: (d) => formatNumber(d.attempts) },
  { key: 'last', header: 'Last response', cell: lastResponse },
  { key: 'next', header: 'Next attempt', cell: (d) => when(d.nextAttemptAt, 'None') },
  { key: 'created', header: 'Created', cell: (d) => when(d.createdAt, '') },
  { key: 'delivered', header: 'Delivered', cell: (d) => when(d.deliveredAt, 'Not delivered') },
]

/**
 * FR-498, §4.114: one webhook's deliveries of the last 30 days, newest first, paged with Load more: the event, where it
 * stands, its attempts, the last HTTP status or error, the next attempt, and when it was created and delivered.
 */
export function WebhookDeliveries({ appId, webhookId, url }: { appId: string; webhookId: string; url: string }) {
  const deliveries = useAppWebhookDeliveries(appId, webhookId)
  const rows = deliveries.data?.pages.flatMap((p) => p.items) ?? []

  if (deliveries.isPending) {
    return <SkeletonTable />
  }
  if (deliveries.isError) {
    return (
      <ErrorState
        error={deliveries.error}
        onRetry={() => void deliveries.refetch()}
        title="The deliveries couldn't load"
        context="appWebhooks"
      />
    )
  }
  return (
    <div className="flex flex-col gap-3">
      {rows.length > 0 && (
        <p role="status" aria-live="polite" className="text-sm text-muted-foreground">
          {`Showing ${formatNumber(rows.length)} ${rows.length === 1 ? 'delivery' : 'deliveries'}, newest first${deliveries.hasNextPage ? '. More are available' : ''}`}
        </p>
      )}
      <DataTable
        caption={`Deliveries to ${url}`}
        columns={columns}
        rows={rows}
        rowKey={(d) => d.id}
        busy={deliveries.isFetchingNextPage}
        empty={<EmptyState title="No deliveries yet">Deliveries of the last 30 days show here. Send a test to try the URL.</EmptyState>}
      />
      {deliveries.hasNextPage && (
        <div>
          <Button
            variant="secondary"
            pending={deliveries.isFetchingNextPage}
            pendingLabel="Loading more deliveries…"
            onClick={() => void deliveries.fetchNextPage()}
          >
            Load more<span className="sr-only"> deliveries to {url}</span>
          </Button>
        </div>
      )}
    </div>
  )
}
