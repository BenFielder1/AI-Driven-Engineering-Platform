import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { EmptyState, ErrorState, LoadingState } from '../../components/ui/states'
import { errorMessage } from '../../lib/errors'
import { useLockProjectArtifactVersion, useProjectArtifactVersions } from '../api/project-artifact-hooks'
import type { ProjectArtifactVersion } from '../api/types'
import { formatDateTime } from '../../lib/format'
import { artifactStatusLabels } from '../labels'
import { canAddArtifactVersions, canLockArtifactVersions, type PipelineAccess } from '../run-control/access'
import { AddVersionDialog } from './add-version-dialog'
import { editableContent, formatLabels, isLockable, newestLocked, type ProjectArtifactEntry } from './model'
import { VersionCompare } from './version-compare'

const v = (n: number) => `v${String(n)}`

function VersionsTable({
  artifact,
  versions,
  locked,
  canLock,
  onLock,
}: {
  artifact: ProjectArtifactEntry
  versions: readonly ProjectArtifactVersion[]
  locked: number | null
  canLock: boolean
  onLock: (version: number) => void
}) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full border-collapse text-sm">
        <caption className="sr-only">Versions of {artifact.title}</caption>
        <thead>
          <tr className="border-b border-border text-left text-xs text-muted-foreground">
            <th scope="col" className="py-2 pr-3 font-medium">
              Version
            </th>
            <th scope="col" className="py-2 pr-3 font-medium">
              Status
            </th>
            <th scope="col" className="py-2 pr-3 font-medium">
              Created
            </th>
            {canLock && (
              <th scope="col" className="py-2 font-medium">
                <span className="sr-only">Actions</span>
              </th>
            )}
          </tr>
        </thead>
        <tbody>
          {versions.map((version) => (
            <tr key={version.version} data-status={version.status ?? undefined} className="border-b border-border/60 last:border-b-0">
              <th scope="row" className="py-2 pr-3 text-left font-mono font-normal">
                {v(version.version)}
              </th>
              <td className="py-2 pr-3">
                <div className="flex flex-wrap gap-1">
                  {version.status && <Badge>{artifactStatusLabels[version.status]}</Badge>}
                  {version.version === locked && <Badge tone="success">Newest locked</Badge>}
                </div>
              </td>
              <td className="py-2 pr-3">
                <time dateTime={version.createdAt}>{formatDateTime(version.createdAt)}</time>
                {version.createdBy && <span> by {version.createdBy.name}</span>}
              </td>
              {canLock && (
                <td className="py-2 text-right">
                  {isLockable(version, locked) && (
                    <Button
                      variant="secondary"
                      aria-label={`Lock ${v(version.version)} of ${artifact.title}`}
                      onClick={() => {
                        onLock(version.version)
                      }}
                    >
                      Lock {v(version.version)}
                    </Button>
                  )}
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/**
 * FR-372: one project-scope artifact: its title and format, which version is newest locked (what runs started now
 * pin, §4.76), its versions with their statuses, Add version (Contributor and up), Lock on drafts (Owner, after a
 * confirmation), and a version's content or the changes between two. Viewers see the list and contents only.
 */
export function ProjectArtifactCard({ projectId, artifact, access }: { projectId: string; artifact: ProjectArtifactEntry; access: PipelineAccess }) {
  const ref = { projectId, pipelineId: artifact.pipelineId, key: artifact.key }
  const versions = useProjectArtifactVersions(ref)
  const lock = useLockProjectArtifactVersion(ref)
  const [adding, setAdding] = useState(false)
  const [confirming, setConfirming] = useState<number | null>(null)
  const addButton = useRef<HTMLButtonElement>(null)
  const headingId = `project-artifact-${artifact.key}-title`
  const canAdd = canAddArtifactVersions(access)
  const canLock = canLockArtifactVersions(access)
  const list = versions.data ?? []
  const locked = newestLocked(list)

  const onConfirmLock = () => {
    if (confirming === null) {
      return
    }
    const version = confirming
    lock.mutate(version, {
      onSuccess: () => {
        toast.success(`${artifact.title} ${v(version)} locked. Runs started from now on use it.`)
      },
      onSettled: () => {
        setConfirming(null)
      },
    })
  }

  let body
  if (versions.isPending) {
    body = <LoadingState label={`Loading ${artifact.title} versions…`} />
  } else if (versions.isError) {
    body = <ErrorState error={versions.error} onRetry={() => void versions.refetch()} title={`The versions of ${artifact.title} couldn't load`} />
  } else if (list.length === 0) {
    body = (
      <EmptyState title={`No versions of ${artifact.title} yet`}>
        {canAdd
          ? `Add a version of ${artifact.title} to start runs.`
          : `Runs can start once a Contributor adds a version of ${artifact.title} and an Owner locks it.`}
      </EmptyState>
    )
  } else {
    body = (
      <>
        <VersionsTable artifact={artifact} versions={list} locked={locked} canLock={canLock} onLock={setConfirming} />
        {lock.isError && (
          <Alert tone="error" role="alert" title="The version wasn't locked">
            <p>{errorMessage(lock.error, 'lockProjectArtifactVersion')}</p>
          </Alert>
        )}
        <VersionCompare artifact={artifact} versions={list} />
      </>
    )
  }

  return (
    <article aria-labelledby={headingId} className="flex min-w-0 flex-col gap-3 rounded-lg border border-border/60 p-3">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="flex min-w-0 flex-col gap-1">
          <h4 id={headingId} className="break-words text-sm font-semibold">
            {artifact.title}
          </h4>
          <p className="text-sm text-muted-foreground">
            {formatLabels[artifact.format]}
            {versions.isSuccess &&
              (locked === null ? ' · No locked version yet: runs that read it can’t start.' : ` · Newest locked: ${v(locked)}`)}
          </p>
        </div>
        {canAdd && versions.isSuccess && (
          <Button
            ref={addButton}
            variant="secondary"
            aria-label={`Add version of ${artifact.title}`}
            onClick={() => {
              setAdding(true)
            }}
          >
            Add version
          </Button>
        )}
      </div>
      {body}
      {adding && (
        <AddVersionDialog
          projectId={projectId}
          artifact={artifact}
          initialValue={editableContent(list[0], artifact.format)}
          fallbackFocusRef={addButton}
          onClose={() => {
            setAdding(false)
          }}
          onAdded={(added) => {
            setAdding(false)
            lock.reset()
            toast.success(
              added.status === 'locked'
                ? `${artifact.title} ${v(added.version)} added and locked.`
                : `${artifact.title} ${v(added.version)} added as a draft.`,
            )
          }}
        />
      )}
      <ConfirmDialog
        open={confirming !== null}
        title={`Lock ${artifact.title} ${v(confirming ?? 0)}?`}
        confirmLabel="Lock version"
        pendingLabel="Locking…"
        pending={lock.isPending}
        onConfirm={onConfirmLock}
        onCancel={() => {
          setConfirming(null)
        }}
      >
        Runs started from now on read this version. Runs already running keep the version they started with, and a locked
        version can’t be changed: add a new version instead.
      </ConfirmDialog>
    </article>
  )
}
