import { Package, Plus } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'

import { DataTable, type DataTableColumn, type TableSort } from '../../../components/shared/data-table'
import { EmptyState } from '../../../components/shared/empty-state'
import { PageHeader } from '../../../components/shared/page-header'
import { panelClass } from '../../../components/shared/panel-class'
import { SkeletonTable } from '../../../components/shared/skeletons'
import { Badge } from '../../../components/ui/badge'
import { Button } from '../../../components/ui/button'
import { buttonClasses } from '../../../components/ui/button-classes'
import { resultSummary } from '../../../components/ui/result-summary'
import { SelectField } from '../../../components/ui/select-field'
import { ErrorState } from '../../../components/ui/states'
import { TextField } from '../../../components/ui/text-field'
import { formatNumber } from '../../../lib/format'
import { Link } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import { roleLabels } from '../../projects/labels'
import { oneOf, SEARCH_DEBOUNCE_MS } from '../../projects/projects-search'
import { HeaderAction } from '../../shell/header-actions'
import {
  ENGINE_PROJECTS_PAGE_SIZE,
  useEngineProjects,
  type EngineProjectSummary,
} from '../engine-projects-api'
import {
  engineSortBys,
  packSourceLabels,
  packSources,
  sourceOfPackKind,
  type EngineProjectsSearch,
  type EngineSortBy,
} from './engine-projects-search'
import { DateTime } from '../../../components/shared/date-time'

const sortByLabels: Record<EngineSortBy, string> = { updated: 'Last updated', created: 'Created', name: 'Name' }

/** The copy of SPEC §7's empty state for /engine. */
export const ENGINE_EMPTY_COPY = 'Create an engine project to build or run a pack'

/** FR-573: the empty state's real starts: an official pack (/engine/new with the pack choice open) or a blank pack. */
function StartLinks() {
  return (
    <>
      <Link to="/engine/new" search={{ source: 'official' }} className={buttonClasses('primary')}>
        <Package className="size-4" aria-hidden />
        Start from an official pack
      </Link>
      <Link to="/engine/new" className={buttonClasses('secondary')}>
        <Plus className="size-4" aria-hidden />
        Start blank
      </Link>
    </>
  )
}

/** FR-445: the project's pending gates (`ProjectSummaryDto.pendingGates`), linking to the gate inbox. */
function PendingGates({ count }: { count: number }) {
  if (count === 0) {
    return <span className="text-muted-foreground">None</span>
  }
  return (
    <Link to="/gates" className="font-medium text-primary underline-offset-4 hover:underline">
      {formatNumber(count)}
      <span className="sr-only"> pending {count === 1 ? 'gate' : 'gates'}</span>
    </Link>
  )
}

const columns: DataTableColumn<EngineProjectSummary>[] = [
  {
    key: 'name',
    header: 'Engine project',
    primary: true,
    sortValue: (p) => p.name,
    cell: (p) => (
      <Link
        to="/engine/$id"
        params={{ id: p.id }}
        className="font-medium break-words whitespace-normal text-primary underline-offset-4 hover:underline"
      >
        {p.name}
      </Link>
    ),
  },
  {
    key: 'pack',
    header: 'Pack',
    cell: (p) => {
      const source = sourceOfPackKind(p.pack?.kind)
      return (
        <span className="flex flex-wrap items-center gap-1.5">
          <span className="break-words">{p.pack?.title ?? '—'}</span>
          {source && <Badge tone={source === 'official' ? 'info' : 'neutral'}>{packSourceLabels[source]}</Badge>}
        </span>
      )
    },
  },
  {
    key: 'gates',
    header: 'Pending gates',
    numeric: true,
    cell: (p) => <PendingGates count={p.pendingGates} />,
  },
  { key: 'role', header: 'Your role', cell: (p) => (p.myRole ? roleLabels[p.myRole] : 'Admin (not a member)') },
  {
    key: 'updated',
    header: 'Updated',
    sortValue: (p) => p.updatedAt,
    cell: (p) => <DateTime iso={p.updatedAt} />,
  },
]

/**
 * /engine (FR-445, SPEC §7): the caller's engine projects with search, sort, a pack-source filter (own, official) and
 * pending-gate counts, kept in the URL. The list endpoint has no pack-source filter, so it applies to the page shown
 * (every pack is official until PR 3 adds user packs).
 */
export function EngineProjectsListPage({
  search,
  onSearchChange,
}: {
  search: EngineProjectsSearch
  onSearchChange: (next: EngineProjectsSearch) => void
}) {
  const page = search.page ?? 1
  const sortBy = search.sortBy ?? 'updated'
  const sortOrder = search.sortOrder ?? 'desc'
  const projects = useEngineProjects({ page, limit: ENGINE_PROJECTS_PAGE_SIZE, search: search.search, sortBy, sortOrder })
  const filtered = Boolean(search.search ?? search.source)

  const update = (patch: Partial<EngineProjectsSearch>) => {
    onSearchChange({ ...search, ...patch, page: undefined })
  }

  const rows = projects.data?.items.filter((p) => !search.source || sourceOfPackKind(p.pack?.kind) === search.source) ?? []
  const tableSort: TableSort | null = sortBy === 'created' ? null : { key: sortBy, dir: sortOrder }

  return (
    <>
      <PageHeader title="Engine projects" description="Projects that run a pack's pipelines, outside the software lifecycle." className="mb-6" />
      <HeaderAction>
        <Link to="/engine/new" className={buttonClasses('primary')}>
          <Plus className="size-4" aria-hidden />
          <span className="max-sm:sr-only">New engine project</span>
        </Link>
      </HeaderAction>

      <EngineProjectFilters search={search} onChange={update} />

      {projects.isPending && <SkeletonTable />}
      {projects.isError && (
        <ErrorState error={projects.error} onRetry={() => void projects.refetch()} title="Your engine projects couldn't load" />
      )}
      {projects.isSuccess && projects.data.total === 0 && !filtered && (
        <EmptyState variant="no_data" title="No engine projects yet" description={`${ENGINE_EMPTY_COPY}.`} action={<StartLinks />} />
      )}
      {projects.isSuccess && rows.length === 0 && (projects.data.total > 0 || filtered) && (
        <EmptyState
          variant="no_data"
          title="No engine projects match your filters"
          action={
            <Button
              variant="secondary"
              onClick={() => {
                onSearchChange({ sortBy: search.sortBy, sortOrder: search.sortOrder })
              }}
            >
              Clear filters
            </Button>
          }
        />
      )}
      {projects.isSuccess && rows.length > 0 && (
        <>
          <p role="status" aria-live="polite" className="mb-3 text-sm text-muted-foreground">
            {search.source
              ? `${formatNumber(rows.length)} ${rows.length === 1 ? 'engine project' : 'engine projects'} with ${packSourceLabels[search.source].toLowerCase()}s on this page`
              : resultSummary(projects.data.page, projects.data.limit, rows.length, projects.data.total, 'engine project')}
          </p>
          <DataTable
            caption="Engine projects"
            columns={columns}
            rows={rows}
            rowKey={(p) => p.id}
            busy={projects.isPlaceholderData}
            sort={tableSort}
            onSortChange={(next) => {
              const key = oneOf(engineSortBys, next.key) ?? 'updated'
              update({ sortBy: key === 'updated' ? undefined : key, sortOrder: next.dir === 'desc' ? undefined : next.dir })
            }}
            pageSize={projects.data.limit}
            page={projects.data.page}
            total={projects.data.total}
            onPageChange={(next) => {
              onSearchChange({ ...search, page: next > 1 ? next : undefined })
            }}
          />
        </>
      )}
    </>
  )
}

function EngineProjectFilters({
  search,
  onChange,
}: {
  search: EngineProjectsSearch
  onChange: (patch: Partial<EngineProjectsSearch>) => void
}) {
  const urlText = search.search ?? ''
  const [text, setText] = useState(urlText)
  const [lastUrlText, setLastUrlText] = useState(urlText)

  // The URL changed from elsewhere (e.g. "Clear filters"): show its value.
  if (urlText !== lastUrlText) {
    setLastUrlText(urlText)
    setText(urlText)
  }

  const onChangeRef = useRef(onChange)
  useEffect(() => {
    onChangeRef.current = onChange
  })

  useEffect(() => {
    if (text.trim() === urlText) {
      return undefined
    }
    const timer = setTimeout(() => {
      onChangeRef.current({ search: text.trim() || undefined })
    }, SEARCH_DEBOUNCE_MS)
    return () => {
      clearTimeout(timer)
    }
  }, [text, urlText])

  return (
    <form
      role="search"
      aria-label="Filter engine projects"
      onSubmit={(e) => {
        e.preventDefault()
        onChange({ search: text.trim() || undefined })
      }}
      className={cn(panelClass, 'mb-5 grid grid-cols-1 gap-3 p-4 sm:grid-cols-2 lg:grid-cols-4')}
    >
      <TextField
        id="engine-projects-search"
        label="Search by name"
        type="search"
        value={text}
        maxLength={200}
        onChange={(e) => {
          setText(e.target.value)
        }}
      />
      <SelectField
        id="engine-projects-source"
        label="Pack source"
        value={search.source ?? ''}
        onChange={(e) => {
          onChange({ source: oneOf(packSources, e.target.value) })
        }}
      >
        <option value="">Any source</option>
        {packSources.map((s) => (
          <option key={s} value={s}>
            {packSourceLabels[s]}
          </option>
        ))}
      </SelectField>
      <SelectField
        id="engine-projects-sort-by"
        label="Sort by"
        value={search.sortBy ?? 'updated'}
        onChange={(e) => {
          const v = oneOf(engineSortBys, e.target.value)
          onChange({ sortBy: v === 'updated' ? undefined : v })
        }}
      >
        {engineSortBys.map((value) => (
          <option key={value} value={value}>
            {sortByLabels[value]}
          </option>
        ))}
      </SelectField>
      <SelectField
        id="engine-projects-sort-order"
        label="Order"
        value={search.sortOrder ?? 'desc'}
        onChange={(e) => {
          const v = oneOf(['asc', 'desc'] as const, e.target.value)
          onChange({ sortOrder: v === 'desc' ? undefined : v })
        }}
      >
        <option value="desc">Descending</option>
        <option value="asc">Ascending</option>
      </SelectField>
    </form>
  )
}
