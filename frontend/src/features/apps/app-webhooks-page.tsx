import { useRef, useState, type RefObject } from 'react'
import { toast } from 'sonner'

import { PageHeader } from '../../components/shared/page-header'
import { panelClass } from '../../components/shared/panel-class'
import { SkeletonPage, SkeletonTable } from '../../components/shared/skeletons'
import { Alert } from '../../components/ui/alert'
import { buttonClasses } from '../../components/ui/button-classes'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { EmptyState, ErrorState } from '../../components/ui/states'
import { errorMessage, isApiError, messageFor } from '../../lib/errors'
import { keyedElement } from '../../lib/focus-target'
import { formatNumber } from '../../lib/format'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { AppNotFound } from './app-detail-page'
import { useOwnsApp } from './app-runs-api'
import { useApp } from './apps-api'
import { CopyField, ShownOnce } from './copy-field'
import { WebhookForm } from './webhook-form'
import { APP_WEBHOOK_LIMIT, WEBHOOK_SIGNATURE_DOCS } from './webhook-model'
import { WebhookRow } from './webhook-row'
import {
  useAppWebhooks,
  useCreateAppWebhook,
  useDeleteAppWebhook,
  useRotateAppWebhookSecret,
  type AppWebhook,
  type AppWebhookWithSecret,
} from './webhooks-api'

/** FR-498: the copy for an app with no webhooks. */
export const APP_WEBHOOKS_EMPTY_COPY =
  'A webhook tells your software when a run starts, ends or waits at a gate, so it needn’t poll. Add one below.'

/** A signing secret on screen: held only in this component's state, gone on "I've saved it" or a reload. */
interface Revealed extends AppWebhookWithSecret {
  rotated: boolean
}

interface Pending { action: 'rotate' | 'delete'; webhook: AppWebhook }

/** FR-498, §4.114: the new or rotated signing secret, shown once, with how to verify deliveries. */
function SecretShownOnce({ revealed, onDone, returnFocusRef }: { revealed: Revealed; onDone: () => void; returnFocusRef: RefObject<HTMLElement | null> }) {
  return (
    <ShownOnce
      title={revealed.rotated ? 'New signing secret' : 'Webhook added'}
      warning="Copy the signing secret and store it now, where your software verifies deliveries. It won't be shown again."
      returnFocusRef={returnFocusRef}
      onDone={onDone}
    >
      <CopyField label={`Signing secret for ${revealed.webhook.url}`} value={revealed.secret} copyLabel="Copy signing secret" />
      {revealed.rotated && (
        <p className="text-sm">
          For the next 24 hours each delivery carries two <code className="font-mono">v1=</code> signatures, one per secret,
          so your software keeps working while you deploy this one.
        </p>
      )}
      <p className="text-sm">
        Each delivery is signed in <code className="font-mono">X-Tevrin-Signature</code>.{' '}
        <a href={WEBHOOK_SIGNATURE_DOCS} target="_blank" rel="noopener noreferrer" className="text-primary underline-offset-4 hover:underline">
          How to verify the signature<span className="sr-only"> (opens in a new tab)</span>
        </a>
      </p>
    </ShownOnce>
  )
}

const confirmCopy = {
  rotate: { title: 'Rotate the signing secret?', label: 'Rotate secret', pending: 'Rotating…' },
  delete: { title: 'Delete this webhook?', label: 'Delete webhook', pending: 'Deleting…' },
} as const

/** FR-498: the webhooks, add, rotate and delete (owner only). */
function WebhooksSection({ appId }: { appId: string }) {
  const webhooks = useAppWebhooks(appId)
  const create = useCreateAppWebhook(appId)
  const rotate = useRotateAppWebhookSecret(appId)
  const remove = useDeleteAppWebhook(appId)
  const [revealed, setRevealed] = useState<Revealed | null>(null)
  const [confirm, setConfirm] = useState<Pending | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const listRef = useRef<HTMLDivElement>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  const returnRef = useRef<HTMLElement | null>(null)
  const count = webhooks.data?.length ?? 0
  const atLimit = count >= APP_WEBHOOK_LIMIT

  const reveal = (value: AppWebhookWithSecret, rotated: boolean) => {
    // Where focus goes after "I've saved it": the rotated webhook's Rotate button, else the list heading.
    returnRef.current = rotated ? keyedElement(listRef.current, `rotate:${value.webhook.id}`) : headingRef.current
    setRevealed({ ...value, rotated })
  }

  function runConfirmed() {
    if (!confirm) {
      return
    }
    const { webhook } = confirm
    setActionError(null)
    if (confirm.action === 'rotate') {
      rotate.mutate(webhook.id, {
        onSuccess: (value) => {
          setConfirm(null)
          reveal(value, true)
          rotate.reset()
        },
        onError: (error) => {
          rotate.reset()
          setConfirm(null)
          setActionError(errorMessage(error, 'appWebhookRotate'))
        },
      })
    } else {
      remove.mutate(webhook.id, {
        onSuccess: () => {
          setConfirm(null)
          if (revealed?.webhook.id === webhook.id) {
            setRevealed(null)
          }
          toast.success('Webhook deleted.')
        },
        onError: (error) => {
          setConfirm(null)
          setActionError(errorMessage(error, 'appWebhookDelete'))
        },
      })
    }
  }

  let list
  if (webhooks.isPending) {
    list = <SkeletonTable />
  } else if (webhooks.isError) {
    list = <ErrorState error={webhooks.error} onRetry={() => void webhooks.refetch()} title="The webhooks couldn't load" context="appWebhooks" />
  } else if (webhooks.data.length === 0) {
    list = <EmptyState title="No webhooks yet">{APP_WEBHOOKS_EMPTY_COPY}</EmptyState>
  } else {
    list = (
      <div ref={listRef}>
        {webhooks.data.map((w) => (
          <WebhookRow
            key={w.id}
            appId={appId}
            webhook={w}
            onRotate={(webhook) => {
              setActionError(null)
              setConfirm({ action: 'rotate', webhook })
            }}
            onDelete={(webhook) => {
              setActionError(null)
              setConfirm({ action: 'delete', webhook })
            }}
          />
        ))}
      </div>
    )
  }

  return (
    <>
      {revealed && (
        <SecretShownOnce
          revealed={revealed}
          returnFocusRef={returnRef}
          onDone={() => {
            setRevealed(null)
          }}
        />
      )}
      <section aria-labelledby="app-webhooks-title" className={cn(panelClass, 'flex flex-col gap-2 p-4 sm:p-6')}>
        <h2 id="app-webhooks-title" ref={headingRef} tabIndex={-1} className="text-lg outline-none focus-visible:ring-2">
          Webhooks
        </h2>
        {webhooks.isSuccess && (
          <p className="text-sm text-muted-foreground">
            {`${formatNumber(count)} of ${String(APP_WEBHOOK_LIMIT)} webhooks. Failed deliveries are retried 5 times; after 20 failures in a row a webhook pauses and you're emailed.`}
          </p>
        )}
        {actionError !== null && (
          <Alert tone="error" role="alert" title="That didn't work">
            <p>{actionError}</p>
          </Alert>
        )}
        {list}
      </section>

      {webhooks.isSuccess && (
        <section aria-labelledby="app-webhook-add-title" className={cn(panelClass, 'flex flex-col gap-4 p-4 sm:p-6')}>
          <h2 id="app-webhook-add-title" className="text-lg">
            Add a webhook
          </h2>
          {atLimit ? (
            <Alert tone="info" role="status" title="Webhook limit reached">
              <p>{messageFor('LIMIT_EXCEEDED', 'appWebhookSave')}</p>
            </Alert>
          ) : (
            <WebhookForm
              label="Add a webhook"
              submitLabel="Add webhook"
              pendingLabel="Adding…"
              errorTitle="We couldn't add the webhook"
              errorContext="appWebhookSave"
              resetOnSuccess
              onSubmit={async (values) => {
                const created = await create.mutateAsync(values)
                // The secret lives only in `revealed`: drop the mutation's copy.
                create.reset()
                reveal(created, false)
              }}
            />
          )}
        </section>
      )}

      <ConfirmDialog
        open={confirm !== null}
        title={confirm ? confirmCopy[confirm.action].title : ''}
        confirmLabel={confirm ? confirmCopy[confirm.action].label : ''}
        pendingLabel={confirm ? confirmCopy[confirm.action].pending : undefined}
        pending={rotate.isPending || remove.isPending}
        destructive
        fallbackFocusRef={headingRef}
        onConfirm={runConfirmed}
        onCancel={() => {
          setConfirm(null)
        }}
      >
        {confirm?.action === 'rotate' && (
          <p>
            A new signing secret is shown once. For 24 hours both secrets sign: each delivery carries two{' '}
            <code className="font-mono">v1=</code> signatures, one per secret, so your software keeps working while you deploy
            the new one. After that only the new secret signs.
          </p>
        )}
        {confirm?.action === 'delete' && (
          <p>
            Nothing more is sent to <span className="font-mono break-all">{confirm.webhook.url}</span>, and its deliveries are
            deleted with it. This can&apos;t be undone.
          </p>
        )}
      </ConfirmDialog>
    </>
  )
}

/**
 * /apps/{id}/webhooks (FR-498, SPEC §7): the app's webhooks with their events and state, add (the signing secret shows
 * once), edit, pause or resume, send a test, rotate the secret with a 24-hour overlap, delete, and each one's
 * deliveries. Owner-only: an admin reading someone else's app is told so (the API answers 404 for them).
 */
export function AppWebhooksPage({ appId }: { appId: string }) {
  const app = useApp(appId)
  const owner = useOwnsApp(appId)

  if (app.isPending || owner.pending) {
    return <SkeletonPage />
  }
  if (app.isError) {
    if (isApiError(app.error, 'NOT_FOUND') || isApiError(app.error, 'FORBIDDEN')) {
      return <AppNotFound />
    }
    return <ErrorState error={app.error} onRetry={() => void app.refetch()} title="The app couldn't load" />
  }
  if (owner.error) {
    return <ErrorState error={owner.error} onRetry={owner.retry} title="The app couldn't load" />
  }
  return (
    <>
      <PageHeader
        title={`${app.data.name} webhooks`}
        description="Signed HTTPS calls to your software when its runs and gates change."
        actions={
          <Link to="/apps/$appId" params={{ appId }} className={buttonClasses('ghost')}>
            Back to the app
          </Link>
        }
        className="mb-6"
      />
      {owner.owns ? (
        <div className="flex max-w-4xl flex-col gap-6">
          <WebhooksSection appId={appId} />
        </div>
      ) : (
        <Alert tone="info" role="status" title="Only the app's owner manages its webhooks">
          <p>An app&apos;s webhooks belong to the user who registered it.</p>
        </Alert>
      )}
    </>
  )
}
