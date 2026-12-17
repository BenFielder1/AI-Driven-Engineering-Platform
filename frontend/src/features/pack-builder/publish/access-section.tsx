import { useState } from 'react'
import { toast } from 'sonner'

import { Badge, type BadgeTone } from '../../../components/ui/badge'
import { Button } from '../../../components/ui/button'
import { ConfirmDialog } from '../../../components/ui/confirm-dialog'
import { ErrorState } from '../../../components/ui/states'
import { Section } from '../../../engine/pages/run-states'
import { errorMessage } from '../../../lib/errors'
import { formatNumber } from '../../../lib/format'
import { Loading } from '../builder-common'
import { usePackAccessApps, useSetAppBlocked, type PackAccessApp } from './publish-api'
import { DateTime } from '../../../components/shared/date-time'

/** §4.109, as the publisher sees each state. */
const stateCopy: Record<PackAccessApp['state'], { label: string; tone: BadgeTone }> = {
  active: { label: 'Active', tone: 'success' },
  removed: { label: 'Removed by its owner', tone: 'neutral' },
  blocked: { label: 'Blocked', tone: 'danger' },
  revoked: { label: 'Revoked', tone: 'warning' },
}

const runsText = (n: number) => `${formatNumber(n)} ${n === 1 ? 'run' : 'runs'}`

/** FR-488: one app: name, owner, granted date, state and its runs per version in the last 30 days, with Block or Unblock. */
function AccessRow({ app, onBlock, onUnblock, unblocking }: { app: PackAccessApp; onBlock: () => void; onUnblock: () => void; unblocking: boolean }) {
  const state = stateCopy[app.state]
  const runs = app.runsLast30Days
  return (
    <li className="flex flex-wrap items-start justify-between gap-3 p-3 text-sm">
      <div className="flex min-w-0 flex-col gap-1">
        <div className="flex flex-wrap items-center gap-2">
          <p className="font-medium break-all">{app.appName}</p>
          <Badge tone={state.tone}>{state.label}</Badge>
        </div>
        <p className="text-muted-foreground">
          Owner {app.ownerName ?? 'a deleted account'} · Granted <DateTime iso={app.grantedAt} />
        </p>
        {runs.every((r) => r.runs === 0) ? (
          <p className="text-muted-foreground">No runs in the last 30 days.</p>
        ) : (
          <p>
            Runs in the last 30 days: {runs.map((r) => `${r.version}: ${runsText(r.runs)}`).join(' · ')}
          </p>
        )}
      </div>
      {app.state !== 'revoked' && (
        // One button whose action follows the state, so focus stays on it after Block or Unblock.
        <Button
          variant={app.state === 'blocked' ? 'secondary' : 'ghost'}
          aria-label={app.state === 'blocked' ? `Unblock ${app.appName}` : `Block ${app.appName}`}
          pending={unblocking}
          pendingLabel="Unblocking…"
          onClick={app.state === 'blocked' ? onUnblock : onBlock}
        >
          {app.state === 'blocked' ? 'Unblock' : 'Block'}
        </Button>
      )}
    </li>
  )
}

/**
 * FR-487, FR-488: the Publish page's apps with access (Owners only): every app with a grant in any state, its owner's
 * display name, granted date, state and run counts for the last 30 days per version. It shows no run content, inputs,
 * subjects or consumer secret values: the API's answer has none. Block ends an app's access at once and refuses its
 * requests; Unblock lets it request access again.
 */
export function AccessSection({ projectId }: { projectId: string }) {
  const apps = usePackAccessApps(projectId, true)
  const setBlocked = useSetAppBlocked(projectId)
  const [blocking, setBlocking] = useState<PackAccessApp | null>(null)

  const change = (app: PackAccessApp, action: 'block' | 'unblock') => {
    setBlocked.mutate(
      { appId: app.appId, action },
      {
        onSuccess: () => {
          setBlocking(null)
          toast.success(action === 'block' ? `${app.appName} blocked.` : `${app.appName} unblocked. It can request access again.`)
        },
        onError: (error) => {
          setBlocking(null)
          toast.error(errorMessage(error, 'packAccessBlock'))
        },
      },
    )
  }

  let body
  if (apps.isPending) {
    body = <Loading label="Loading the apps with access…" />
  } else if (apps.isError) {
    body = <ErrorState error={apps.error} onRetry={() => void apps.refetch()} title="The apps with access couldn't load" />
  } else if (apps.data.length === 0) {
    body = <p className="text-sm text-muted-foreground">No app has requested access yet.</p>
  } else {
    body = (
      <ul aria-label="Apps with access" className="flex flex-col divide-y divide-border/60 rounded-xl border border-border">
        {apps.data.map((app) => (
          <AccessRow
            key={app.appId}
            app={app}
            unblocking={setBlocked.isPending && setBlocked.variables.appId === app.appId && setBlocked.variables.action === 'unblock'}
            onBlock={() => {
              setBlocking(app)
            }}
            onUnblock={() => {
              change(app, 'unblock')
            }}
          />
        ))}
      </ul>
    )
  }

  return (
    <Section id="publish-access-title" title="Apps with access">
      <p className="mb-3 text-sm text-muted-foreground">
        Apps that requested this pack. You see how much they use it, never their runs&apos; content, inputs, subjects or
        secret values.
      </p>
      {body}
      <ConfirmDialog
        open={blocking !== null}
        title={blocking ? `Block ${blocking.appName}?` : ''}
        confirmLabel="Block app"
        pendingLabel="Blocking…"
        pending={setBlocked.isPending}
        destructive
        onCancel={() => {
          setBlocking(null)
        }}
        onConfirm={() => {
          if (blocking) {
            change(blocking, 'block')
          }
        }}
      >
        Its access ends at once: its token requests for this pack get invalid_scope and its calls are refused. It can&apos;t
        request access again until you unblock it.
      </ConfirmDialog>
    </Section>
  )
}
