import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { DataTable, type DataTableColumn } from '../../components/shared/data-table'
import { EmptyState } from '../../components/shared/empty-state'
import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { errorMessage, isApiError } from '../../lib/errors'
import { formatNumber } from '../../lib/format'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { useAppWorkspaces, useDeleteAppWorkspace, type AppWorkspace } from './app-runs-api'
import { DateTime } from '../../components/shared/date-time'

const runsText = (n: number) => `${formatNumber(n)} ${n === 1 ? 'run' : 'runs'}`

/**
 * FR-500, §4.112: the app's workspaces (one per workflow and subject) with their run counts, each with a link to its
 * runs and Delete. Deleting asks first (it removes the workspace's runs and artifacts); afterwards focus moves to the
 * section's heading, as the row is gone. A 404 (already deleted) says so and refreshes the list.
 */
export function AppWorkspacesSection({ appId }: { appId: string }) {
  const workspaces = useAppWorkspaces(appId)
  const remove = useDeleteAppWorkspace(appId)
  const [pending, setPending] = useState<AppWorkspace | null>(null)
  const [result, setResult] = useState<{ tone: 'success' | 'error'; text: string } | null>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)

  const columns: DataTableColumn<AppWorkspace>[] = [
    { key: 'subject', header: 'Subject', primary: true, cell: (w) => <span className="font-mono break-all">{w.subject}</span> },
    { key: 'workflow', header: 'Workflow', cell: (w) => w.workflow },
    { key: 'runs', header: 'Runs', numeric: true, cell: (w) => formatNumber(w.runs) },
    { key: 'created', header: 'Created', cell: (w) => <DateTime iso={w.createdAt} /> },
    {
      key: 'actions',
      header: 'Actions',
      cell: (w) => (
        <div className="flex flex-wrap gap-2">
          <Link
            to="/apps/$appId/runs"
            params={{ appId }}
            search={{ workflow: w.workflow, subject: w.subject }}
            aria-label={`View runs for ${w.subject} in ${w.workflow}`}
            className="inline-flex min-h-11 items-center text-primary underline-offset-4 hover:underline"
          >
            View runs
          </Link>
          <Button
            variant="ghost"
            aria-label={`Delete workspace ${w.subject} in ${w.workflow}`}
            onClick={() => {
              setResult(null)
              setPending(w)
            }}
          >
            Delete
          </Button>
        </div>
      ),
    },
  ]

  function confirmDelete() {
    if (!pending) {
      return
    }
    const target = pending
    remove.mutate(target.id, {
      onSuccess: () => {
        setPending(null)
        toast.success(`Workspace ${target.subject} deleted.`)
        setResult({ tone: 'success', text: `Deleted the ${target.workflow} workspace for ${target.subject} and its ${runsText(target.runs)}.` })
      },
      onError: (error) => {
        setPending(null)
        setResult({ tone: 'error', text: errorMessage(error, 'deleteAppWorkspace') })
        if (isApiError(error, 'NOT_FOUND')) {
          // Already deleted: its row goes when the list refreshes, so focus moves to the heading as after a delete.
          window.requestAnimationFrame(() => headingRef.current?.focus())
        }
      },
    })
  }

  return (
    <section aria-labelledby="app-workspaces-title" className={cn(panelClass, 'flex flex-col gap-3 p-4')}>
      <h2 id="app-workspaces-title" ref={headingRef} tabIndex={-1} className="text-lg">
        Workspaces
      </h2>
      <p className="text-sm text-muted-foreground">
        Each workflow and subject your app uses has its own workspace, holding that subject&apos;s runs and artifacts.
      </p>
      {result && (
        <Alert tone={result.tone} role={result.tone === 'error' ? 'alert' : 'status'}>
          <p>{result.text}</p>
        </Alert>
      )}
      {workspaces.isPending && <LoadingState label="Loading workspaces…" />}
      {workspaces.isError && (
        <ErrorState error={workspaces.error} onRetry={() => void workspaces.refetch()} title="The workspaces couldn't load" />
      )}
      {workspaces.isSuccess && (
        <DataTable
          caption="Workspaces"
          columns={columns}
          rows={workspaces.data}
          rowKey={(w) => w.id}
          empty={
            <EmptyState
              variant="no_data"
              headingLevel={3}
              title="No workspaces"
              description="A workspace is created when your app starts its first run for a workflow and subject."
            />
          }
        />
      )}
      <ConfirmDialog
        open={pending !== null}
        title="Delete this workspace?"
        confirmLabel="Delete workspace"
        pendingLabel="Deleting…"
        pending={remove.isPending}
        destructive
        fallbackFocusRef={headingRef}
        onConfirm={confirmDelete}
        onCancel={() => {
          setPending(null)
        }}
      >
        {pending &&
          `This deletes the ${pending.workflow} workspace for ${pending.subject} with its ${runsText(pending.runs)} and their artifacts. This can’t be undone. The app’s next run for this subject starts a new workspace.`}
      </ConfirmDialog>
    </section>
  )
}
