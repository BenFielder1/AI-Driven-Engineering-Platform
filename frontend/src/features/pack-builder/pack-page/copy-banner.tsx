import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { Alert } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { ConfirmDialog } from '../../../components/ui/confirm-dialog'
import { errorMessage, isApiError } from '../../../lib/errors'
import { canDiscardPackChanges } from '../../../lib/permissions'
import { useEngineProject } from '../../engine-projects/project/engine-project-access'
import { useDiscardPackChanges, usePackSummary, type PackCopy, type PackDifference, type PackPage } from './pack-page-api'

const kindLabels: Record<string, string> = {
  agent: 'Agent',
  artifact: 'Artefact template',
  tool: 'Tool',
  rule: 'Rule',
  flow: 'Flow',
  pipeline: 'Pipeline',
  secret: 'Secret',
}
const changeLabels: Record<PackDifference['change'], string> = { added: 'added', changed: 'changed', removed: 'removed' }

function Differences({ items, label }: { items: readonly PackDifference[]; label: string }) {
  return (
    <ul aria-label={label} className="mt-1 flex list-disc flex-col gap-0.5 pl-5">
      {items.map((d) => (
        <li key={`${d.kind}:${d.key}`}>
          {kindLabels[d.kind] ?? d.kind} <code className="font-mono text-xs">{d.key}</code> {changeLabels[d.change]}
        </li>
      ))}
    </ul>
  )
}

/** FR-624: the copy's own edits and, apart from them, Tevrin's updates to the official pack since the copy was made. */
function CopyDetails({ copy }: { copy: PackCopy }) {
  return (
    <div className="mt-2 grid gap-3 md:grid-cols-2">
      <div data-testid="copy-differences">
        <p className="font-medium">Your changes</p>
        {copy.differences.length === 0 ? (
          <p className="text-muted-foreground">Nothing differs from the official pack you started from.</p>
        ) : (
          <Differences items={copy.differences} label="Your changes" />
        )}
      </div>
      <div data-testid="copy-origin-updates">
        <p className="font-medium">Tevrin&apos;s updates to {copy.originTitle}</p>
        {copy.originUpdates.length === 0 ? (
          <p className="text-muted-foreground">None since you made your copy.</p>
        ) : (
          <>
            <Differences items={copy.originUpdates} label={`Tevrin's updates to ${copy.originTitle}`} />
            <p className="mt-1 text-muted-foreground">They aren&apos;t in your copy. Nothing merges by itself: keep your copy, or discard it to take them.</p>
          </>
        )}
      </div>
    </div>
  )
}

/**
 * FR-624, D-1.1.0-41: discard the copy's changes and follow the official pack again (Owner only), after a confirmation.
 * Sends the summary's version; a copy edited since is 409 CONFLICT, so the summary is refetched and the user told.
 */
function DiscardChanges({ page, copy }: { page: PackPage; copy: PackCopy }) {
  const { project } = useEngineProject()
  const discard = useDiscardPackChanges(project.id)
  const summary = usePackSummary(project.id)
  const [confirming, setConfirming] = useState(false)
  const [failure, setFailure] = useState<string | null>(null)
  const opener = useRef<HTMLButtonElement>(null)
  return (
    <div className="mt-3 flex flex-col gap-2">
      {failure && (
        <Alert tone="warning" role="alert">
          {failure}
        </Alert>
      )}
      <div>
        <Button
          ref={opener}
          variant="danger"
          onClick={() => {
            setFailure(null)
            setConfirming(true)
          }}
        >
          Discard changes and follow the official pack again
        </Button>
      </div>
      <ConfirmDialog
        open={confirming}
        title={`Discard your changes to ${copy.originTitle}?`}
        confirmLabel="Discard changes"
        pendingLabel="Discarding…"
        pending={discard.isPending}
        destructive
        fallbackFocusRef={opener}
        onCancel={() => {
          setConfirming(false)
        }}
        onConfirm={() => {
          if (page.version === null) {
            return
          }
          discard.mutate(page.version, {
            onSuccess: () => {
              setConfirming(false)
              toast.success(`Your changes were discarded. This project follows ${copy.originTitle} again.`)
            },
            onError: (error) => {
              setConfirming(false)
              setFailure(errorMessage(error, 'discardPackChanges'))
              if (isApiError(error, 'CONFLICT') || isApiError(error, 'PROJECT_KIND_MISMATCH')) {
                void summary.refetch()
              }
            },
          })
        }}
      >
        Your copy&apos;s components and secrets are removed, and the project runs {copy.originTitle} as Tevrin updates it. Runs
        already started keep the version they started with. This can&apos;t be undone.
      </ConfirmDialog>
    </div>
  )
}

/**
 * FR-624, §7.4: the Overview's banner for a project copy: "Edited copy of …", the copy's own changes and Tevrin's
 * updates shown apart, and (Owner) Discard changes. Nothing for a pack that isn't a copy.
 */
export function CopyBanner({ page }: { page: PackPage }) {
  const { access } = useEngineProject()
  const copy = page.copy
  if (!copy) {
    return null
  }
  return (
    <section aria-labelledby="pack-copy-banner" data-testid="copy-banner">
      <Alert tone={copy.newerOriginAvailable ? 'warning' : 'info'}>
        <h3 id="pack-copy-banner" className="font-semibold">
          Edited copy of {copy.originTitle}
        </h3>
        <p>You&apos;re editing your own copy of {copy.originTitle}. The original doesn&apos;t change.</p>
        {copy.newerOriginAvailable && <p className="mt-1 font-medium">Tevrin has updated {copy.originTitle} since you made your copy.</p>}
        <CopyDetails copy={copy} />
        {canDiscardPackChanges(access.role) && page.version !== null && <DiscardChanges page={page} copy={copy} />}
      </Alert>
    </section>
  )
}
