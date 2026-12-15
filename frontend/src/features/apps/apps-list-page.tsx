import { ExternalLink, Plus } from 'lucide-react'

import { DataTable, type DataTableColumn } from '../../components/shared/data-table'
import { EmptyState } from '../../components/shared/empty-state'
import { PageHeader } from '../../components/shared/page-header'
import { SkeletonTable } from '../../components/shared/skeletons'
import { StatusBadge } from '../../components/shared/status-badge'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState } from '../../components/ui/states'
import { formatDateTime, formatNumber } from '../../lib/format'
import { Link } from '../../lib/navigation'
import { DOCS_URL } from '../../lib/site'
import { HeaderAction } from '../shell/header-actions'
import { APPS_EMPTY_COPY, appStatusLabels, appStatusTones } from './app-rules'
import { useApps, type DeveloperApp } from './apps-api'
import { InitialAccessTokenPanel } from './initial-access-token-panel'

/** FR-472: a user has at most 20 apps; at the limit the create button gives way to a note. */
export const MAX_APPS = 20

/** FR-573: the integration guide on the docs site (docs/guides/integrate-a-workflow.md). */
export const INTEGRATION_GUIDE_URL = `${DOCS_URL}guides/integrate-a-workflow/`

/** FR-573: the empty state's real starts: register an app, and the guide to calling a workflow from your software. */
function EmptyActions() {
  return (
    <>
      <Link to="/apps/new" className={buttonClasses('primary')}>
        <Plus className="size-4" aria-hidden />
        Register an app
      </Link>
      <a href={INTEGRATION_GUIDE_URL} target="_blank" rel="noreferrer" className={buttonClasses('secondary')}>
        Read the integration guide
        <span className="sr-only"> (opens in a new tab)</span>
        <ExternalLink className="size-4" aria-hidden />
      </a>
    </>
  )
}

const columns: DataTableColumn<DeveloperApp>[] = [
  {
    key: 'name',
    header: 'App',
    primary: true,
    sortValue: (a) => a.name,
    cell: (a) => (
      <Link
        to="/apps/$appId"
        params={{ appId: a.id }}
        className="font-medium break-words whitespace-normal text-primary underline-offset-4 hover:underline"
      >
        {a.name}
      </Link>
    ),
  },
  {
    key: 'status',
    header: 'Status',
    sortValue: (a) => a.status,
    cell: (a) => <StatusBadge tone={appStatusTones[a.status]}>{appStatusLabels[a.status]}</StatusBadge>,
  },
  { key: 'workflows', header: 'Workflows', numeric: true, sortValue: (a) => a.workflowCount, cell: (a) => formatNumber(a.workflowCount) },
  {
    key: 'lastUsed',
    header: 'Last used',
    sortValue: (a) => a.lastUsedAt ?? '',
    cell: (a) => (a.lastUsedAt ? <time dateTime={a.lastUsedAt}>{formatDateTime(a.lastUsedAt)}</time> : <span className="text-muted-foreground">Never</span>),
  },
  {
    key: 'created',
    header: 'Created',
    hideOnMobile: true,
    sortValue: (a) => a.createdAt,
    cell: (a) => <time dateTime={a.createdAt}>{formatDateTime(a.createdAt)}</time>,
  },
]

/**
 * /apps (FR-476, SPEC §7): the user's developer apps with status, workflow count and last use, and a way to register
 * one. The list never carries a secret. Below it, the initial access token panel for registering apps from code (FR-475).
 */
export function AppsListPage() {
  const apps = useApps()
  const atLimit = apps.isSuccess && apps.data.length >= MAX_APPS

  return (
    <>
      <PageHeader
        title="Apps"
        description="OAuth clients your own software uses to start and read workflow runs through the consumer API."
        className="mb-6"
      />
      {!atLimit && (
        <HeaderAction>
          <Link to="/apps/new" className={buttonClasses('primary')}>
            <Plus className="size-4" aria-hidden />
            <span className="max-sm:sr-only">New app</span>
          </Link>
        </HeaderAction>
      )}

      {apps.isPending && <SkeletonTable />}
      {apps.isError && <ErrorState error={apps.error} onRetry={() => void apps.refetch()} title="Your apps couldn't load" />}
      {apps.isSuccess && apps.data.length === 0 && (
        <EmptyState variant="no_data" title="No apps yet" description={`${APPS_EMPTY_COPY}.`} action={<EmptyActions />} />
      )}
      {apps.isSuccess && apps.data.length > 0 && (
        <>
          <p role="status" aria-live="polite" className="mb-3 text-sm text-muted-foreground">
            {atLimit
              ? `You have ${formatNumber(apps.data.length)} apps, the most you can have. Delete one to register another.`
              : `${formatNumber(apps.data.length)} ${apps.data.length === 1 ? 'app' : 'apps'} of ${formatNumber(MAX_APPS)}`}
          </p>
          <DataTable caption="Apps" columns={columns} rows={apps.data} rowKey={(a) => a.id} />
        </>
      )}

      <InitialAccessTokenPanel className="mt-8" />
    </>
  )
}
