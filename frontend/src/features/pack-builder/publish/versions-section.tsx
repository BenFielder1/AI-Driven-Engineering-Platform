import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { DataTable, type DataTableColumn } from '../../../components/shared/data-table'
import { Badge } from '../../../components/ui/badge'
import { Button } from '../../../components/ui/button'
import { ConfirmDialog } from '../../../components/ui/confirm-dialog'
import { ErrorState } from '../../../components/ui/states'
import { MarkdownView } from '../../../engine/markdown/markdown-view'
import { Section } from '../../../engine/pages/run-states'
import { errorMessage } from '../../../lib/errors'
import { keyedElement } from '../../../lib/focus-target'
import { formatDateTime } from '../../../lib/format'
import { Loading } from '../builder-common'
import { usePackVersions, useWithdrawVersion, type PackVersion } from './publish-api'
import { PublishForm } from './publish-form'

/**
 * FR-564: the versions as the shared table (stacked rows below 768 px). Release notes stay a disclosure in their cell,
 * and the state cell is focusable (not tabbable) so focus can land there once a version's Withdraw button has gone.
 */
function versionColumns(owner: boolean, onWithdraw: (version: string) => void): DataTableColumn<PackVersion>[] {
  return [
    { key: 'version', header: 'Version', primary: true, cell: (v) => <span className="font-medium">{v.version}</span> },
    {
      key: 'state',
      header: 'State',
      cell: (v) => (
        <span tabIndex={-1} data-focus-key={`version:${v.version}`} className="inline-flex rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring">
          {v.state === 'withdrawn' ? <Badge tone="warning">Withdrawn</Badge> : <Badge tone="success">Published</Badge>}
        </span>
      ),
    },
    {
      key: 'published',
      header: 'Published',
      cell: (v) =>
        v.publishedAt ? (
          <span className="text-muted-foreground">
            <time dateTime={v.publishedAt}>{formatDateTime(v.publishedAt)}</time>
            {v.publishedByName && ` by ${v.publishedByName}`}
          </span>
        ) : (
          <span className="text-muted-foreground">—</span>
        ),
    },
    {
      key: 'notes',
      header: 'Release notes',
      className: 'whitespace-normal text-left',
      cell: (v) =>
        v.notes ? (
          <details className="text-left text-sm">
            <summary className="cursor-pointer text-muted-foreground">Release notes</summary>
            <div className="mt-2 max-w-prose">
              <MarkdownView content={v.notes} label={`Release notes for ${v.version}`} />
            </div>
          </details>
        ) : (
          <span className="text-muted-foreground">No release notes.</span>
        ),
    },
    ...(owner
      ? [
          {
            key: 'actions',
            header: 'Actions',
            align: 'right' as const,
            cell: (v: PackVersion) =>
              v.state === 'published' ? (
                <Button
                  variant="secondary"
                  aria-label={`Withdraw version ${v.version}`}
                  onClick={() => {
                    onWithdraw(v.version)
                  }}
                >
                  Withdraw version
                </Button>
              ) : null,
          },
        ]
      : []),
  ]
}

/**
 * FR-479, FR-481: the pack's versions, newest first, with their notes; an Owner withdraws one (new runs of it are
 * refused, active runs finish) and publishes the next. `slug` is null before the first publish.
 */
export function VersionsSection({ projectId, packTitle, slug, owner }: { projectId: string; packTitle: string; slug: string | null; owner: boolean }) {
  const versions = usePackVersions(projectId)
  const withdraw = useWithdrawVersion(projectId)
  const [confirming, setConfirming] = useState<string | null>(null)
  const container = useRef<HTMLDivElement>(null)
  /** After a withdrawal the button is gone (the version isn't published any more): focus goes to its row. */
  const fallback = useRef<HTMLElement | null>(null)

  let body
  if (versions.isPending) {
    body = <Loading label="Loading the versions…" />
  } else if (versions.isError) {
    body = <ErrorState error={versions.error} onRetry={() => void versions.refetch()} title="The versions couldn't load" />
  } else {
    body = (
      <div ref={container} className="flex flex-col gap-4">
        {versions.data.length === 0 ? (
          <p className="text-sm text-muted-foreground">Not published yet. {owner ? 'Publish the first version below.' : 'Only project Owners publish.'}</p>
        ) : (
          <DataTable
            caption="Versions"
            rows={versions.data}
            rowKey={(v) => v.id}
            columns={versionColumns(owner, (version) => {
              setConfirming(version)
            })}
          />
        )}
        {owner && <PublishForm projectId={projectId} packTitle={packTitle} slug={slug} versions={versions.data} />}
      </div>
    )
  }

  return (
    <Section id="publish-versions-title" title="Versions">
      {body}
      <ConfirmDialog
        open={confirming !== null}
        fallbackFocusRef={fallback}
        title={confirming ? `Withdraw version ${confirming}?` : ''}
        confirmLabel="Withdraw version"
        pendingLabel="Withdrawing…"
        pending={withdraw.isPending}
        destructive
        onCancel={() => {
          setConfirming(null)
        }}
        onConfirm={() => {
          if (confirming === null) {
            return
          }
          const version = confirming
          withdraw.mutate(version, {
            onSuccess: () => {
              fallback.current = keyedElement(container.current, `version:${version}`)
              setConfirming(null)
              toast.success(`Version ${version} withdrawn.`)
            },
            onError: (error) => {
              setConfirming(null)
              toast.error(errorMessage(error, 'withdrawPack'))
            },
          })
        }}
      >
        New runs of this version are refused. Runs already going finish. This can&apos;t be undone: publish a new version
        instead.
      </ConfirmDialog>
    </Section>
  )
}
