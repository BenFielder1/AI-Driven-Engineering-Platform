import { DataTable, type DataTableColumn } from '../../components/shared/data-table'
import { EmptyState } from '../../components/shared/empty-state'
import { PageHeader } from '../../components/shared/page-header'
import { panelClass } from '../../components/shared/panel-class'
import { SkeletonPage, SkeletonTable } from '../../components/shared/skeletons'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState } from '../../components/ui/states'
import { RunStatusBadge } from '../../engine/components/run-summary'
import { isApiError } from '../../lib/errors'
import { formatDateTime, formatNumber } from '../../lib/format'
import { Link, useSearch, useSetSearch } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { AppNotFound } from './app-detail-page'
import { AppRunsFilters, filtersFromSearch, hasFilters } from './app-runs-filters'
import { useAppRuns, useAppWorkspaces, useOwnsApp, type AppRun, type AppRunFilters } from './app-runs-api'
import { AppWorkspacesSection } from './app-workspaces-section'
import { useApp } from './apps-api'
import { DateTime } from '../../components/shared/date-time'

/** FR-500: the copy for an app with no runs at all. */
export const APP_RUNS_EMPTY_COPY =
  'Runs start when your software calls the consumer API (POST /v1/workflows/{slug}/runs) with the app’s access token. They show here as they start.'

function runColumns(appId: string): DataTableColumn<AppRun>[] {
  return [
    {
      key: 'pipeline',
      header: 'Run',
      primary: true,
      cell: (r) => (
        <Link
          to="/apps/$appId/runs/$runId"
          params={{ appId, runId: r.id }}
          className="font-medium break-words whitespace-normal text-primary underline-offset-4 hover:underline"
        >
          {r.pipeline}
          <span className="sr-only">, started {formatDateTime(r.startedAt)}</span>
        </Link>
      ),
    },
    { key: 'workflow', header: 'Workflow', cell: (r) => (r.version ? `${r.workflow} ${r.version}` : r.workflow) },
    { key: 'subject', header: 'Subject', cell: (r) => <span className="font-mono break-all">{r.subject}</span> },
    { key: 'status', header: 'Status', cell: (r) => <RunStatusBadge status={r.status} /> },
    { key: 'started', header: 'Started', cell: (r) => <DateTime iso={r.startedAt} /> },
  ]
}

function RunsSection({ appId, filters }: { appId: string; filters: AppRunFilters }) {
  const runs = useAppRuns(appId, filters)
  const workspaces = useAppWorkspaces(appId)
  const setSearch = useSetSearch()
  const workflows = [...new Set((workspaces.data ?? []).map((w) => w.workflow))].sort()
  const rows = runs.data?.pages.flatMap((p) => p.items) ?? []
  const apply = (next: AppRunFilters) => void setSearch({ ...next })
  const filtered = hasFilters(filters)

  return (
    <section aria-labelledby="app-runs-title" className={cn(panelClass, 'flex flex-col gap-4 p-4')}>
      <h2 id="app-runs-title" className="text-lg">
        Runs
      </h2>
      <AppRunsFilters key={JSON.stringify(filters)} filters={filters} workflows={workflows} onApply={apply} />
      {runs.isPending && <SkeletonTable />}
      {runs.isError && (
        <ErrorState error={runs.error} onRetry={() => void runs.refetch()} title="The runs couldn't load" context="appRuns" />
      )}
      {runs.isSuccess && (
        <>
          {rows.length > 0 && (
            <p role="status" aria-live="polite" className="text-sm text-muted-foreground">
              {`Showing ${formatNumber(rows.length)} ${rows.length === 1 ? 'run' : 'runs'}${runs.hasNextPage ? ', newest first. More are available' : ', newest first'}`}
            </p>
          )}
          <DataTable
            caption="Runs"
            columns={runColumns(appId)}
            rows={rows}
            rowKey={(r) => r.id}
            busy={runs.isFetchingNextPage}
            empty={
              filtered ? (
                <EmptyState
                  variant="no_data"
                  headingLevel={3}
                  title="No runs match"
                  description="No run of this app matches these filters."
                  action={
                    <Button variant="secondary" onClick={() => { apply({}) }}>
                      Clear filters
                    </Button>
                  }
                />
              ) : (
                <EmptyState
                  variant="not_started"
                  headingLevel={3}
                  title="No runs yet"
                  description={APP_RUNS_EMPTY_COPY}
                  action={
                    <Link to="/apps/$appId" params={{ appId }} className={buttonClasses('secondary')}>
                      Credentials and endpoints
                    </Link>
                  }
                />
              )
            }
          />
          {runs.hasNextPage && (
            <div>
              <Button
                variant="secondary"
                pending={runs.isFetchingNextPage}
                pendingLabel="Loading more runs…"
                onClick={() => void runs.fetchNextPage()}
              >
                Load more
              </Button>
            </div>
          )}
        </>
      )}
    </section>
  )
}

/**
 * /apps/{id}/runs (FR-500, SPEC §7): the app's runs across workflows and subjects, newest first, filtered by workflow,
 * subject and status and paged with Load more, and below them its workspaces. Owner-only: an admin reading someone
 * else's app is told so (the API answers 404 for them).
 */
export function AppRunsPage({ appId }: { appId: string }) {
  const app = useApp(appId)
  const owner = useOwnsApp(appId)
  const filters = filtersFromSearch(useSearch())

  if (app.isPending || owner.pending) {
    return <SkeletonPage />
  }
  if (app.isError) {
    if (isApiError(app.error, 'NOT_FOUND') || isApiError(app.error, 'FORBIDDEN')) {
      return <AppNotFound />
    }
    return <ErrorState error={app.error} onRetry={() => void app.refetch()} title="The app couldn't load" />
  }
  if (owner.error) {
    return <ErrorState error={owner.error} onRetry={owner.retry} title="The app couldn't load" />
  }
  return (
    <>
      <PageHeader
        title={`${app.data.name} runs`}
        description="What your software started through the consumer API, and the workspaces that hold it."
        actions={
          <Link to="/apps/$appId" params={{ appId }} className={buttonClasses('ghost')}>
            Back to the app
          </Link>
        }
        className="mb-6"
      />
      {owner.owns ? (
        <div className="flex flex-col gap-6">
          <RunsSection appId={appId} filters={filters} />
          <AppWorkspacesSection appId={appId} />
        </div>
      ) : (
        <Alert tone="info" role="status" title="Only the app's owner sees its runs">
          <p>An app&apos;s runs and workspaces belong to the user who registered it.</p>
        </Alert>
      )}
    </>
  )
}
