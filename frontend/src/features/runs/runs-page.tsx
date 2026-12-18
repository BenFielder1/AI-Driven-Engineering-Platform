import { useRef } from 'react'

import { DataTable, type DataTableColumn } from '../../components/shared/data-table'
import { RunUsage, usageCostText } from '../../components/shared/run-usage'
import { Button } from '../../components/ui/button'
import { DetailSheet } from '../../components/ui/modal-dialog'
import { Pagination } from '../../components/ui/pagination'
import { resultSummary } from '../../components/ui/result-summary'
import { SelectField } from '../../components/ui/select-field'
import { EmptyState, ErrorState, LoadingState } from '../../components/ui/states'
import { useDocumentTitle } from '../../lib/use-document-title'
import {
  agentKindLabels,
  agentKinds,
  llmProviderLabels,
} from '../projects/labels'
import { formatCost, formatDateTime, formatDuration, formatNumber } from '../../lib/format'
import { useProjectAccess } from '../projects/project-context'
import { oneOf } from '../projects/projects-search'
import { RelativeTime } from '../projects/relative-time'
import { specialistText } from '../stack/legacy-preset'
import { RunStatusBadge } from './run-badges'
import { RunDetails } from './run-details'
import { isUnfinished } from './run-format'
import { checkpointLabel, useReleaseVersionNames } from '../versions/version-label'
import { useRun, useRuns, type AgentRun } from './runs-api'
import type { RunsSearch } from './runs-search'

interface RunsPageProps {
  search: RunsSearch
  /** Filter and page changes (replace the history entry). */
  onSearchChange: (next: RunsSearch) => void
  /** Opens the detail drawer for a run (pushes a history entry, so Back closes it). */
  onOpenRun: (runId: string) => void
  /** Closes the detail drawer (Close button or Escape). */
  onCloseRun: () => void
}

/** SPEC §7.2: "1.2.0 · checkpoint 4" (every list shows its release version). */
function runVersion(run: AgentRun, versionName: string | undefined): string {
  if (run.checkpoint !== null) {
    return checkpointLabel(versionName, run.checkpoint)
  }
  return versionName ?? '—'
}

/**
 * FR-23, FR-564: the runs as the shared table from 768 px (stacked rows below), newest first as the API pages them. The
 * agent cell opens the detail drawer; every other field is in the drawer too.
 */
function RunsTable({ projectId, runs, onOpen }: { projectId: string; runs: AgentRun[]; onOpen: (run: AgentRun) => void }) {
  const versionName = useReleaseVersionNames(projectId)
  const done = (run: AgentRun) => !isUnfinished(run)
  const columns: DataTableColumn<AgentRun>[] = [
    {
      key: 'agent',
      header: 'Agent',
      primary: true,
      cell: (run) => (
        <button
          type="button"
          onClick={() => {
            onOpen(run)
          }}
          aria-label={`${agentKindLabels[run.agent]} run, started ${formatDateTime(run.createdAt)}`}
          className="min-h-8 text-left font-medium text-primary underline underline-offset-4"
        >
          {agentKindLabels[run.agent]}
        </button>
      ),
    },
    { key: 'specialist', header: 'Specialist', cell: (run) => specialistText(run.agentKey, run.legacyAgentKey) ?? '—' },
    { key: 'model', header: 'Model', cell: (run) => <code className="text-xs">{run.model}</code> },
    { key: 'provider', header: 'Provider', cell: (run) => llmProviderLabels[run.provider] },
    { key: 'credential', header: 'Credential', cell: (run) => run.credentialLabel ?? '—' },
    {
      key: 'version',
      header: 'Version',
      cell: (run) => <span data-testid="run-version">{runVersion(run, versionName(run.releaseVersionId))}</span>,
    },
    {
      key: 'tokens',
      header: 'Tokens in / out',
      numeric: true,
      // FR-605: every input token / output, with the cached share under it.
      cell: (run) =>
        !done(run) ? '—' : run.usage ? <RunUsage usage={run.usage} variant="compact" /> : `${formatNumber(run.inputTokens)} / ${formatNumber(run.outputTokens)}`,
    },
    { key: 'tools', header: 'Tool calls', numeric: true, cell: (run) => formatNumber(run.toolCallCount) },
    {
      key: 'cost',
      header: 'Est. cost',
      numeric: true,
      // FR-602: a model with no price reads "Cost unknown", never $0.00.
      cell: (run) => (!done(run) ? '—' : run.usage ? usageCostText(run.usage.cost) : formatCost(run.costEstimate)),
    },
    { key: 'duration', header: 'Duration', numeric: true, cell: (run) => (done(run) ? formatDuration(run.durationMs) : 'Running…') },
    { key: 'status', header: 'Status', cell: (run) => <RunStatusBadge status={run.status} /> },
    { key: 'started', header: 'Started', cell: (run) => <RelativeTime iso={run.createdAt} /> },
  ]
  return (
    <DataTable
      caption="Agent runs, newest first. Open a run to see all its details."
      rows={runs}
      rowKey={(run) => run.id}
      columns={columns}
    />
  )
}

/**
 * /build/:id/runs (FR-23, SPEC §7): the project's agent runs, newest first, filterable by agent and paged; a row
 * opens a detail drawer with every field, the input artifact versions and the output. Running runs show "Running…"
 * (nothing streams in 0.1.0); live `run` events refresh the list (FR-46).
 */
export function RunsPage({ search, onSearchChange, onOpenRun, onCloseRun }: RunsPageProps) {
  const { project, releaseVersionId } = useProjectAccess()
  useDocumentTitle(`Runs · ${project.name}`)
  const page = search.page ?? 1
  const agent = search.agent ?? null
  const runs = useRuns(project.id, agent, page, releaseVersionId)
  const headingRef = useRef<HTMLHeadingElement>(null)

  const openRunId = search.run ?? null
  const openSummary = runs.data?.items.find((r) => r.id === openRunId)
  // Same query as the drawer content (deduplicated): names the drawer when the run isn't on the current page.
  const openDetail = useRun(project.id, openRunId)
  const openRun = openDetail.data ?? openSummary

  let body
  if (runs.isPending) {
    body = <LoadingState label="Loading runs…" />
  } else if (runs.isError) {
    body = <ErrorState error={runs.error} onRetry={() => void runs.refetch()} title="The runs couldn't load" />
  } else if (runs.data.total === 0 && agent) {
    body = (
      <EmptyState title={`No ${agentKindLabels[agent].toLowerCase()} runs yet`}>
        <Button
          variant="secondary"
          className="mt-3"
          onClick={() => {
            onSearchChange({})
          }}
        >
          Show all agents
        </Button>
      </EmptyState>
    )
  } else if (runs.data.total === 0) {
    body = (
      <EmptyState title="No agent runs yet">
        Runs appear here when an agent works on this project, starting with refinement.
      </EmptyState>
    )
  } else {
    const d = runs.data
    body = (
      <>
        <p role="status" aria-live="polite" className="mb-3 text-sm text-muted-foreground">
          {resultSummary(d.page, d.limit, d.items.length, d.total, 'run')}
        </p>
        <div aria-busy={runs.isPlaceholderData || undefined}>
          <RunsTable
            projectId={project.id}
            runs={d.items}
            onOpen={(run) => {
              onOpenRun(run.id)
            }}
          />
        </div>
        <Pagination
          page={d.page}
          pageCount={Math.max(1, Math.ceil(d.total / d.limit))}
          onPage={(next) => {
            onSearchChange({ ...search, page: next > 1 ? next : undefined, run: undefined })
          }}
        />
      </>
    )
  }

  return (
    <section aria-labelledby="runs-title">
      <div className="mb-4 flex flex-wrap items-end justify-between gap-3">
        <h2 id="runs-title" ref={headingRef} tabIndex={-1} className="text-xl">
          Agent runs
        </h2>
        <SelectField
          id="runs-agent"
          label="Agent"
          value={agent ?? ''}
          className="w-full sm:w-60"
          onChange={(e) => {
            onSearchChange({ agent: oneOf(agentKinds, e.target.value) })
          }}
        >
          <option value="">All agents</option>
          {agentKinds.map((k) => (
            <option key={k} value={k}>
              {agentKindLabels[k]}
            </option>
          ))}
        </SelectField>
      </div>
      {body}
      <DetailSheet
        open={openRunId !== null}
        title={openRun ? `${agentKindLabels[openRun.agent]} run` : 'Agent run'}
        fallbackFocusRef={headingRef}
        onClose={onCloseRun}
      >
        {openRunId && <RunDetails projectId={project.id} runId={openRunId} summary={openSummary} />}
      </DetailSheet>
    </section>
  )
}
