import { useRef, useState } from 'react'
import { toast } from 'sonner'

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

function VersionItem({ version, owner, onWithdraw }: { version: PackVersion; owner: boolean; onWithdraw: () => void }) {
  return (
    // Focusable (not tabbable) so focus can land here once its Withdraw button has gone.
    <li tabIndex={-1} data-focus-key={`version:${version.version}`} className="flex flex-col gap-2 p-3 outline-none focus-visible:ring-2 focus-visible:ring-ring">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <span className="font-medium">{version.version}</span>
        {version.state === 'withdrawn' ? <Badge tone="warning">Withdrawn</Badge> : <Badge tone="success">Published</Badge>}
        {version.publishedAt && (
          <span className="text-muted-foreground">
            <time dateTime={version.publishedAt}>{formatDateTime(version.publishedAt)}</time>
            {version.publishedByName && ` by ${version.publishedByName}`}
          </span>
        )}
      </div>
      {version.notes ? (
        <details className="text-sm">
          <summary className="cursor-pointer text-muted-foreground">Release notes</summary>
          <div className="mt-2">
            <MarkdownView content={version.notes} label={`Release notes for ${version.version}`} />
          </div>
        </details>
      ) : (
        <p className="text-sm text-muted-foreground">No release notes.</p>
      )}
      {owner && version.state === 'published' && (
        <div>
          <Button variant="secondary" aria-label={`Withdraw version ${version.version}`} onClick={onWithdraw}>
            Withdraw version
          </Button>
        </div>
      )}
    </li>
  )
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
          <ol aria-label="Versions" className="flex flex-col divide-y divide-border/60 rounded-lg border border-border">
            {versions.data.map((v) => (
              <VersionItem
                key={v.id}
                version={v}
                owner={owner}
                onWithdraw={() => {
                  setConfirming(v.version)
                }}
              />
            ))}
          </ol>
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
