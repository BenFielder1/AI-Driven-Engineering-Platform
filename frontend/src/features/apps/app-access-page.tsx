import type { UseQueryResult } from '@tanstack/react-query'
import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { DataTable, type DataTableColumn } from '../../components/shared/data-table'
import { EmptyState } from '../../components/shared/empty-state'
import { PageHeader } from '../../components/shared/page-header'
import { SkeletonPage } from '../../components/shared/skeletons'
import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { ErrorState } from '../../components/ui/states'
import { errorMessage, isApiError } from '../../lib/errors'
import { keyedElement } from '../../lib/focus-target'
import { formatDateTime, formatNumber } from '../../lib/format'
import { Link } from '../../lib/navigation'
import {
  useAppAccess,
  useAppPackSecretsFor,
  useRemoveAppAccess,
  useRequestAppAccess,
  type AppGrant,
  type AppPackSecret,
} from './access-api'
import { ACCESS_EMPTY_COPY, blocksRuns, canRequestAgain, GRANTS_MAX, grantStateCopy } from './access-model'
import { AppNotFound } from './app-detail-page'
import { GrantSecrets } from './app-pack-secrets'
import { useApp } from './apps-api'

const grantKey = (slug: string) => `grant:${slug}`

/** SPEC §7 "secrets needed": the active workflows whose runs are refused until the owner gives or confirms a value. */
function SecretsNeeded({ grants, secrets }: { grants: AppGrant[]; secrets: UseQueryResult<AppPackSecret[]>[] }) {
  const needed = grants
    .map((g, i) => ({ grant: g, names: (secrets[i]?.data ?? []).filter(blocksRuns).map((s) => s.name) }))
    .filter((n) => n.grant.state === 'active' && n.names.length > 0)
  if (needed.length === 0) {
    return null
  }
  return (
    <Alert tone="warning" role="status" title="Secrets needed">
      <p>Runs are refused until you give or confirm these values:</p>
      <ul className="mt-1 list-disc pl-5">
        {needed.map((n) => (
          <li key={n.grant.slug}>
            {n.grant.title}: {n.names.join(', ')}
          </li>
        ))}
      </ul>
    </Alert>
  )
}

const grantHeadingId = (slug: string) => `grant-${slug}-title`

/**
 * FR-486, FR-487, FR-564: the workflows the app has (or had) access to, as the shared table (stacked rows below 768 px):
 * title, state, scope, when, and Remove or Request again with a marketplace link. What the state means and the
 * workflow's secrets (with their forms) sit under each row; each row is named by its title.
 */
function GrantsTable({
  appId,
  grants,
  secrets,
  onRemove,
  onRequest,
  requestingSlug,
}: {
  appId: string
  grants: AppGrant[]
  secrets: UseQueryResult<AppPackSecret[]>[]
  onRemove: (grant: AppGrant) => void
  onRequest: (grant: AppGrant) => void
  requestingSlug: string | null
}) {
  const columns: DataTableColumn<AppGrant>[] = [
    {
      key: 'workflow',
      header: 'Workflow',
      primary: true,
      cell: (grant) => (
        <div className="flex flex-wrap items-center gap-2">
          <h2 id={grantHeadingId(grant.slug)} className="text-base">
            {grant.title}
          </h2>
          {grant.official && <Badge tone="info">Official</Badge>}
        </div>
      ),
    },
    {
      key: 'state',
      header: 'State',
      cell: (grant) => {
        const state = grantStateCopy[grant.state]
        return <Badge tone={state.tone}>{state.label}</Badge>
      },
    },
    { key: 'scope', header: 'Scope', cell: (grant) => <code className="font-mono text-xs">{grant.scope}</code> },
    {
      key: 'changed',
      header: 'Granted',
      cell: (grant) => (
        <span className="text-muted-foreground">
          <time dateTime={grant.grantedAt}>{formatDateTime(grant.grantedAt)}</time>
          {grant.changedAt !== grant.grantedAt && (
            <>
              {' '}
              · Changed <time dateTime={grant.changedAt}>{formatDateTime(grant.changedAt)}</time>
            </>
          )}
        </span>
      ),
    },
    {
      key: 'actions',
      header: 'Actions',
      align: 'right',
      cell: (grant) => {
        const again = canRequestAgain(grant.state)
        return (
          <span className="inline-flex flex-wrap justify-end gap-2">
            {grant.state !== 'blocked' && (
              // One button whose action follows the state, so focus stays on it after Remove or Request again.
              <Button
                variant="secondary"
                data-focus-key={grantKey(grant.slug)}
                aria-label={again ? `Request access to ${grant.title} again` : `Remove access to ${grant.title}`}
                pending={again && requestingSlug === grant.slug}
                pendingLabel="Requesting…"
                onClick={() => {
                  if (again) {
                    onRequest(grant)
                  } else {
                    onRemove(grant)
                  }
                }}
              >
                {again ? 'Request again' : 'Remove'}
              </Button>
            )}
            <Link to="/marketplace/$slug" params={{ slug: grant.slug }} className={buttonClasses('ghost')}>
              View in the marketplace<span className="sr-only">: {grant.title}</span>
            </Link>
          </span>
        )
      },
    },
  ]
  return (
    <DataTable
      caption="Workflows"
      rows={grants}
      rowKey={(grant) => grant.slug}
      columns={columns}
      rowLabelledBy={(grant) => grantHeadingId(grant.slug)}
      expand={(grant) => (
        <div className="flex flex-col gap-3 whitespace-normal">
          <p className="text-sm">{grantStateCopy[grant.state].text}</p>
          <GrantSecrets appId={appId} slug={grant.slug} title={grant.title} secrets={secrets[grants.indexOf(grant)]} />
        </div>
      )}
    />
  )
}

/**
 * /apps/{id}/access (FR-486, FR-487, FR-523, SPEC §7): the workflows the app can use, with their state; Remove (the app
 * may request it again; its secret values are kept); a link to the marketplace; and per workflow its `either` and
 * `consumer` secrets with the hosts each is sent to and a form to give, replace, confirm or remove a value. States: empty,
 * secrets needed (banner).
 */
export function AppAccessPage({ appId }: { appId: string }) {
  const app = useApp(appId)
  const grants = useAppAccess(appId)
  const secrets = useAppPackSecretsFor(appId, grants.data?.map((g) => g.slug) ?? [])
  const remove = useRemoveAppAccess(appId)
  const request = useRequestAppAccess(appId)
  const [removing, setRemoving] = useState<AppGrant | null>(null)
  const [requestingSlug, setRequestingSlug] = useState<string | null>(null)
  const list = useRef<HTMLDivElement>(null)
  const fallback = useRef<HTMLElement | null>(null)

  if (app.isPending) {
    return <SkeletonPage />
  }
  if (app.isError) {
    if (isApiError(app.error, 'NOT_FOUND') || isApiError(app.error, 'FORBIDDEN')) {
      return <AppNotFound />
    }
    return <ErrorState error={app.error} onRetry={() => void app.refetch()} title="The app couldn't load" />
  }

  /** After a grant changes, it moves to the top (newest change first): keep focus on its button. */
  const refocus = (slug: string) => {
    window.requestAnimationFrame(() => keyedElement(list.current, grantKey(slug))?.focus())
  }

  const requestAgain = (grant: AppGrant) => {
    setRequestingSlug(grant.slug)
    request.mutate(grant.slug, {
      onSuccess: () => {
        toast.success(`${app.data.name} has access to ${grant.title} again.`)
        refocus(grant.slug)
      },
      onError: (error) => toast.error(errorMessage(error, 'requestAppAccess')),
      onSettled: () => {
        setRequestingSlug(null)
      },
    })
  }

  let body
  if (grants.isPending) {
    body = <SkeletonPage />
  } else if (grants.isError) {
    body = <ErrorState error={grants.error} onRetry={() => void grants.refetch()} title="The app's access couldn't load" />
  } else if (grants.data.length === 0) {
    body = (
      <EmptyState
        variant="no_data"
        headingLevel={2}
        title={ACCESS_EMPTY_COPY}
        description="Find a workflow in the marketplace and request access from its page. Access is granted at once."
        action={
          <Link to="/marketplace" className={buttonClasses('secondary')}>
            Browse the marketplace
          </Link>
        }
      />
    )
  } else {
    const active = grants.data.filter((g) => g.state === 'active').length
    body = (
      <>
        <SecretsNeeded grants={grants.data} secrets={secrets} />
        <p className="text-sm text-muted-foreground">
          {formatNumber(active)} of {formatNumber(GRANTS_MAX)} workflows in use.{' '}
          <Link to="/marketplace" className="text-primary underline-offset-4 hover:underline">
            Find more in the marketplace
          </Link>
        </p>
        <div ref={list}>
          <GrantsTable
            appId={appId}
            grants={grants.data}
            secrets={secrets}
            onRemove={setRemoving}
            onRequest={requestAgain}
            requestingSlug={requestingSlug}
          />
        </div>
      </>
    )
  }

  return (
    <>
      <PageHeader
        title="Access"
        documentTitle={`Access · ${app.data.name}`}
        description={
          <>
            The workflows{' '}
            <Link to="/apps/$appId" params={{ appId }} className="text-primary underline-offset-4 hover:underline">
              {app.data.name}
            </Link>{' '}
            can use, and the values they need from you.
          </>
        }
        className="mb-6"
      />
      <div className="flex max-w-5xl flex-col gap-4">{body}</div>
      <ConfirmDialog
        open={removing !== null}
        fallbackFocusRef={fallback}
        title={removing ? `Remove access to ${removing.title}?` : ''}
        confirmLabel="Remove access"
        pendingLabel="Removing…"
        pending={remove.isPending}
        destructive
        onCancel={() => {
          setRemoving(null)
        }}
        onConfirm={() => {
          if (removing === null) {
            return
          }
          const grant = removing
          remove.mutate(grant.slug, {
            onSuccess: () => {
              fallback.current = keyedElement(list.current, grantKey(grant.slug))
              setRemoving(null)
              toast.success(`${app.data.name} no longer has access to ${grant.title}.`)
              refocus(grant.slug)
            },
            onError: (error) => {
              setRemoving(null)
              toast.error(errorMessage(error, 'removeAppAccess'))
            },
          })
        }}
      >
        {`${app.data.name} loses it at once: its token requests for ${removing?.scope ?? 'the scope'} get invalid_scope and the consumer API refuses its calls. Its secret values are kept, so you can request access again later.`}
      </ConfirmDialog>
    </>
  )
}
