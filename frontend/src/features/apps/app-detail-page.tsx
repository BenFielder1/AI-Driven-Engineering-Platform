import { useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'

import { EmptyState } from '../../components/shared/empty-state'
import { PageHeader } from '../../components/shared/page-header'
import { panelClass } from '../../components/shared/panel-class'
import { SkeletonPage } from '../../components/shared/skeletons'
import { StatusBadge } from '../../components/shared/status-badge'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { ErrorState } from '../../components/ui/states'
import { errorMessage, isApiError, messageFor } from '../../lib/errors'
import { formatDateTime, formatNumber } from '../../lib/format'
import { Link, useNavigate } from '../../lib/navigation'
import { useDocumentTitle } from '../../lib/use-document-title'
import { cn } from '../../lib/utils'
import { AppDetailsForm } from './app-details-form'
import { appStatusLabels, appStatusTones, SECRET_ENV_VAR, tokenRequestSnippet } from './app-rules'
import { appKeys, useApp, useApps, useDeleteApp, useRotateAppSecret, useSetAppStatus, type DeveloperAppDetail, type DeveloperAppSecret } from './apps-api'
import { CopyField, ShownOnce } from './copy-field'
import { AppLlmStatus } from './app-llm-status'
import { InitialAccessTokenPanel } from './initial-access-token-panel'

export function AppNotFound() {
  useDocumentTitle('App not found')
  return (
    <EmptyState
      variant="no_data"
      headingLevel={1}
      title="App not found"
      description="It may have been deleted, or it belongs to someone else."
      action={
        <Link to="/apps" className={buttonClasses('secondary')}>
          Back to apps
        </Link>
      }
      className="my-6"
    />
  )
}

/** FR-476: the client id, the endpoints and a ready-to-run token request whose secret comes from the environment. */
function ConnectSection({ app }: { app: DeveloperAppDetail }) {
  return (
    <section aria-labelledby="app-connect-title" className={cn(panelClass, 'flex flex-col gap-4 p-4 sm:p-6')}>
      <h2 id="app-connect-title" className="text-lg">
        Credentials and endpoints
      </h2>
      <CopyField label="Client id" value={app.clientId} copyLabel="Copy client id" />
      <div className="flex flex-col gap-1">
        <h3 className="text-sm font-medium">Client secret</h3>
        <p className="text-sm text-muted-foreground">
          Hidden. It was shown once when the app was registered. If you&apos;ve lost it, rotate it below to get a new one.
        </p>
      </div>
      <CopyField label="Token endpoint" value={app.endpoints.tokenEndpoint} copyLabel="Copy token endpoint" />
      <CopyField
        label="Consumer API base URL"
        value={app.endpoints.consumerApiBaseUrl}
        copyLabel="Copy consumer API base URL"
        hint={
          <>
            Routes start with <code className="font-mono">/v1</code>. Send the access token as a Bearer token.
          </>
        }
      />
      <CopyField
        label="Token request"
        multiline
        value={tokenRequestSnippet(app.endpoints.tokenEndpoint, app.clientId)}
        copyLabel="Copy token request"
        hint={
          <>
            Set <code className="font-mono">{SECRET_ENV_VAR}</code> to the client secret first. To call a workflow, add{' '}
            <code className="font-mono">--data &apos;scope=pack:&lt;workflow&gt;&apos;</code> once the app has access to
            it.
          </>
        }
      />
    </section>
  )
}

type PendingAction = 'rotate' | 'disable' | 'delete'

const confirmCopy: Record<PendingAction, { title: string; label: string; pending: string; body: string }> = {
  rotate: {
    title: 'Rotate the client secret?',
    label: 'Rotate secret',
    pending: 'Rotating…',
    body: 'The current secret stops working at once. Anything using it gets invalid_client until you give it the new one.',
  },
  disable: {
    title: 'Disable this app?',
    label: 'Disable app',
    pending: 'Disabling…',
    body: "The app can't get tokens, and the consumer API refuses its calls, until you enable it again.",
  },
  delete: {
    title: 'Delete this app?',
    label: 'Delete app',
    pending: 'Deleting…',
    body: 'Its client id and secret stop working and its workflow access is removed. This can’t be undone.',
  },
}

/**
 * /apps/{id} (FR-473, FR-476, SPEC §7): the app's credentials and endpoints, a ready-to-run token request (never with
 * the secret), its details, rotate (the new secret shows once), disable or enable, delete, and the initial access token
 * panel. A disabled app shows a banner. Secrets are held only in this component's state.
 */
export function AppDetailPage({ appId }: { appId: string }) {
  const app = useApp(appId)
  // FR-497, FR-500: the LLM binding and the runs are owner-only (an admin may read another user's app): GET /api/apps lists only the caller's own.
  const ownsApp = useApps().data?.some((a) => a.id === appId) === true
  const rotate = useRotateAppSecret(appId)
  const setStatus = useSetAppStatus(appId)
  const remove = useDeleteApp(appId)
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [rotated, setRotated] = useState<DeveloperAppSecret | null>(null)
  const [confirm, setConfirm] = useState<PendingAction | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const rotateRef = useRef<HTMLButtonElement>(null)

  if (app.isPending) {
    return <SkeletonPage />
  }
  if (app.isError) {
    if (isApiError(app.error, 'NOT_FOUND') || isApiError(app.error, 'FORBIDDEN')) {
      return <AppNotFound />
    }
    return <ErrorState error={app.error} onRetry={() => void app.refetch()} title="The app couldn't load" />
  }

  const current = app.data
  const disabled = current.status === 'disabled'
  const failed = (error: unknown) => {
    setConfirm(null)
    setActionError(errorMessage(error))
  }

  function runConfirmed() {
    setActionError(null)
    if (confirm === 'rotate') {
      rotate.mutate(undefined, {
        onSuccess: (secret) => {
          setConfirm(null)
          setRotated(secret)
          // The new secret lives only in `rotated`: drop the mutation's copy.
          rotate.reset()
        },
        onError: (error) => {
          rotate.reset()
          failed(error)
        },
      })
    } else if (confirm === 'disable') {
      setStatus.mutate('disable', { onSuccess: () => { setConfirm(null) }, onError: failed })
    } else if (confirm === 'delete') {
      remove.mutate(undefined, {
        onSuccess: () => {
          toast.success(`${current.name} deleted.`)
          // Leave the page first: removing the query while this page observes it would refetch a 404.
          void navigate({ to: '/apps' }).then(() => {
            queryClient.removeQueries({ queryKey: appKeys.detail(appId) })
          })
        },
        onError: failed,
      })
    }
  }

  return (
    <>
      <PageHeader
        title={current.name}
        description={current.description ?? undefined}
        actions={<StatusBadge tone={appStatusTones[current.status]}>{appStatusLabels[current.status]}</StatusBadge>}
        className="mb-4"
      />
      <p className="mb-6 text-sm text-muted-foreground">
        {formatNumber(current.workflowCount)} {current.workflowCount === 1 ? 'workflow' : 'workflows'} · Last used{' '}
        {current.lastUsedAt ? <time dateTime={current.lastUsedAt}>{formatDateTime(current.lastUsedAt)}</time> : 'never'} · Registered{' '}
        <time dateTime={current.createdAt}>{formatDateTime(current.createdAt)}</time>
        {current.websiteUrl && (
          <>
            {' '}
            ·{' '}
            <a href={current.websiteUrl} rel="noopener noreferrer" target="_blank" className="text-primary underline-offset-4 hover:underline">
              Website<span className="sr-only"> (opens in a new tab)</span>
            </a>
          </>
        )}
      </p>

      <div className="flex max-w-3xl flex-col gap-6">
        {disabled && (
          <Alert tone="warning" role="status" title={messageFor('APP_DISABLED')}>
            <p>Its token requests get invalid_client and the consumer API refuses its calls. Enable it to use it again.</p>
          </Alert>
        )}
        {actionError !== null && (
          <Alert tone="error" role="alert" title="That didn't work">
            <p>{actionError}</p>
          </Alert>
        )}
        {rotated && (
          <ShownOnce
            title="New client secret"
            warning="Copy the new secret now. It won't be shown again. The old secret has stopped working."
            returnFocusRef={rotateRef}
            onDone={() => {
              setRotated(null)
            }}
          >
            <CopyField label="Client id" value={rotated.clientId} copyLabel="Copy client id" />
            <CopyField label="New client secret" value={rotated.clientSecret} copyLabel="Copy new client secret" />
          </ShownOnce>
        )}

        <ConnectSection app={current} />
        {ownsApp && <AppLlmStatus appId={appId} />}
        {ownsApp && (
          // FR-500: the runs and workspaces are the owner's (the API answers 404 to anyone else, an admin included).
          <section aria-labelledby="app-runs-link-title" className={cn(panelClass, 'flex flex-col gap-3 p-4 sm:p-6')}>
            <h2 id="app-runs-link-title" className="text-lg">
              Runs
            </h2>
            <p className="text-sm text-muted-foreground">
              The runs your software started through the consumer API, and the workspace each subject&apos;s runs live in.
            </p>
            <div>
              <Link to="/apps/$appId/runs" params={{ appId }} className={buttonClasses('secondary')}>
                Runs and workspaces
              </Link>
            </div>
          </section>
        )}
        {ownsApp && (
          // FR-498: webhooks are the owner's too.
          <section aria-labelledby="app-webhooks-link-title" className={cn(panelClass, 'flex flex-col gap-3 p-4 sm:p-6')}>
            <h2 id="app-webhooks-link-title" className="text-lg">
              Webhooks
            </h2>
            <p className="text-sm text-muted-foreground">
              Signed calls to your software when its runs start, end or wait at a gate, so it needn&apos;t poll.
            </p>
            <div>
              <Link to="/apps/$appId/webhooks" params={{ appId }} className={buttonClasses('secondary')}>
                Manage webhooks
              </Link>
            </div>
          </section>
        )}
        <section aria-labelledby="app-workflows-title" className={cn(panelClass, 'flex flex-col gap-3 p-4 sm:p-6')}>
          <h2 id="app-workflows-title" className="text-lg">
            Workflows
          </h2>
          <p className="text-sm text-muted-foreground">
            Request access from a workflow&apos;s page in the marketplace. The Access page lists what the app can use and
            the values its workflows need from you.
          </p>
          <div className="flex flex-wrap gap-2">
            <Link to="/apps/$appId/access" params={{ appId }} className={buttonClasses('secondary')}>
              Access and secrets
            </Link>
            <Link to="/marketplace" className={buttonClasses('ghost')}>
              Browse the marketplace
            </Link>
          </div>
        </section>
        <AppDetailsForm app={current} />
        <InitialAccessTokenPanel />

        <section aria-labelledby="app-manage-title" className={cn(panelClass, 'flex flex-col gap-3 p-4 sm:p-6')}>
          <h2 id="app-manage-title" className="text-lg">
            Manage
          </h2>
          <div className="flex flex-wrap gap-2">
            <Button ref={rotateRef} variant="secondary" onClick={() => { setConfirm('rotate') }}>
              Rotate secret
            </Button>
            {disabled ? (
              <Button
                variant="secondary"
                pending={setStatus.isPending}
                pendingLabel="Enabling…"
                onClick={() => {
                  setActionError(null)
                  setStatus.mutate('enable', { onError: failed })
                }}
              >
                Enable app
              </Button>
            ) : (
              <Button variant="secondary" onClick={() => { setConfirm('disable') }}>
                Disable app
              </Button>
            )}
            <Button variant="danger" onClick={() => { setConfirm('delete') }}>
              Delete app
            </Button>
          </div>
        </section>
      </div>

      <ConfirmDialog
        open={confirm !== null}
        title={confirm ? confirmCopy[confirm].title : ''}
        confirmLabel={confirm ? confirmCopy[confirm].label : ''}
        pendingLabel={confirm ? confirmCopy[confirm].pending : undefined}
        pending={rotate.isPending || setStatus.isPending || remove.isPending}
        destructive
        onConfirm={runConfirmed}
        onCancel={() => {
          setConfirm(null)
        }}
      >
        {confirm ? confirmCopy[confirm].body : null}
      </ConfirmDialog>
    </>
  )
}
