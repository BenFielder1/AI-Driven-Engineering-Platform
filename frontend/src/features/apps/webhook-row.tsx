import { useId, useRef, useState } from 'react'
import { toast } from 'sonner'

import { StatusBadge } from '../../components/shared/status-badge'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { errorMessage } from '../../lib/errors'
import { formatDateTime } from '../../lib/format'
import { WebhookDeliveries } from './webhook-deliveries'
import { WebhookForm } from './webhook-form'
import { failureStreakCopy, webhookState } from './webhook-model'
import { useTestAppWebhook, useUpdateAppWebhook, type AppWebhook } from './webhooks-api'

/** What the last Send test did, shown beside the button. */
type TestResult = { ok: true } | { ok: false; message: string }

/** Screen-reader context for a row's repeated action names ("Edit https://…"). */
const For = ({ url }: { url: string }) => <span className="sr-only"> {url}</span>

/**
 * FR-498: one webhook: its URL, events, state (paused with its failure streak), when it was made and when a rotated
 * secret stops signing; edit, pause or resume, send a test, rotate, delete, and its deliveries. Rotate and delete ask
 * first, so the page handles them (`onRotate`, `onDelete`). Each control carries `data-focus-key` for focus return.
 */
export function WebhookRow({
  appId,
  webhook,
  onRotate,
  onDelete,
}: {
  appId: string
  webhook: AppWebhook
  onRotate: (webhook: AppWebhook) => void
  onDelete: (webhook: AppWebhook) => void
}) {
  const titleId = useId()
  const update = useUpdateAppWebhook(appId)
  const test = useTestAppWebhook(appId)
  const [editing, setEditing] = useState(false)
  const [showDeliveries, setShowDeliveries] = useState(false)
  const [testResult, setTestResult] = useState<TestResult | null>(null)
  const [pauseError, setPauseError] = useState<string | null>(null)
  const editRef = useRef<HTMLButtonElement>(null)
  const state = webhookState(webhook)
  const streak = failureStreakCopy(webhook.failureStreak)
  const deliveriesId = `${titleId}-deliveries`

  const closeEdit = () => {
    setEditing(false)
    window.requestAnimationFrame(() => {
      editRef.current?.focus()
    })
  }

  const setPaused = (paused: boolean) => {
    setPauseError(null)
    update.mutate(
      { webhookId: webhook.id, body: { url: null, events: null, paused } },
      {
        onSuccess: () => {
          toast.success(paused ? 'Webhook paused.' : 'Webhook resumed.')
        },
        onError: (error) => {
          setPauseError(errorMessage(error, 'appWebhookSave'))
        },
      },
    )
  }

  const sendTest = () => {
    setTestResult(null)
    test.mutate(webhook.id, {
      onSuccess: () => {
        setTestResult({ ok: true })
        setShowDeliveries(true)
      },
      onError: (error) => {
        setTestResult({ ok: false, message: errorMessage(error, 'appWebhookTest') })
      },
    })
  }

  return (
    <section aria-labelledby={titleId} className="flex flex-col gap-3 border-b border-border py-4 last:border-b-0">
      <div className="flex flex-col gap-2 sm:flex-row sm:items-start sm:justify-between">
        <h3 id={titleId} className="min-w-0 font-mono text-base break-all">
          {webhook.url}
        </h3>
        <StatusBadge tone={state.tone}>{state.label}</StatusBadge>
      </div>
      <dl className="grid gap-x-4 gap-y-1 text-sm sm:grid-cols-[auto_1fr]">
        <dt className="font-medium">Events</dt>
        <dd>
          <ul aria-label={`Events sent to ${webhook.url}`} className="flex flex-wrap gap-x-3 gap-y-1">
            {webhook.events.map((e) => (
              <li key={e}>
                <code className="font-mono">{e}</code>
              </li>
            ))}
          </ul>
        </dd>
        <dt className="font-medium">Created</dt>
        <dd>
          <time dateTime={webhook.createdAt}>{formatDateTime(webhook.createdAt)}</time>
        </dd>
        {streak && (
          <>
            <dt className="font-medium">Failures</dt>
            <dd>{streak}</dd>
          </>
        )}
        {webhook.previousSecretExpiresAt && (
          <>
            <dt className="font-medium">Previous secret</dt>
            <dd>
              Also signs until <time dateTime={webhook.previousSecretExpiresAt}>{formatDateTime(webhook.previousSecretExpiresAt)}</time>
            </dd>
          </>
        )}
      </dl>
      {webhook.paused && (
        <Alert tone="warning" title="Paused">
          <p>Nothing is sent to this URL while it is paused. Resume it to send again: resuming clears the failure streak.</p>
        </Alert>
      )}
      {pauseError && (
        <Alert tone="error" role="alert" title="That didn't work">
          <p>{pauseError}</p>
        </Alert>
      )}

      {editing ? (
        <div className="rounded-lg border border-border p-3">
          <WebhookForm
            label={`Edit the webhook to ${webhook.url}`}
            initial={{ url: webhook.url, events: webhook.events }}
            submitLabel="Save changes"
            pendingLabel="Saving…"
            errorTitle="We couldn't save the webhook"
            errorContext="appWebhookSave"
            onSubmit={async ({ url, events }) => {
              await update.mutateAsync({ webhookId: webhook.id, body: { url, events, paused: null } })
              toast.success('Webhook saved.')
              closeEdit()
            }}
            onCancel={closeEdit}
          />
        </div>
      ) : (
        <div className="flex flex-wrap gap-2">
          <Button ref={editRef} variant="secondary" data-focus-key={`edit:${webhook.id}`} onClick={() => { setEditing(true) }}>
            Edit<For url={webhook.url} />
          </Button>
          <Button
            variant="secondary"
            pending={update.isPending}
            pendingLabel={webhook.paused ? 'Resuming…' : 'Pausing…'}
            onClick={() => { setPaused(!webhook.paused) }}
          >
            {webhook.paused ? 'Resume' : 'Pause'}
            <For url={webhook.url} />
          </Button>
          <Button variant="secondary" pending={test.isPending} pendingLabel="Sending…" onClick={sendTest}>
            Send test<For url={webhook.url} />
          </Button>
          <Button variant="secondary" data-focus-key={`rotate:${webhook.id}`} onClick={() => { onRotate(webhook) }}>
            Rotate secret<For url={webhook.url} />
          </Button>
          <Button variant="danger" onClick={() => { onDelete(webhook) }}>
            Delete<For url={webhook.url} />
          </Button>
        </div>
      )}

      <div role="status" aria-live="polite" className="text-sm">
        {testResult?.ok === true && 'Test delivery queued. It shows in the deliveries as Pending, then Delivered once your URL answers with a 2xx.'}
      </div>
      {testResult?.ok === false && (
        <Alert tone="error" role="alert" title="The test wasn't sent">
          <p>{testResult.message}</p>
        </Alert>
      )}

      <div>
        <Button
          variant="ghost"
          aria-expanded={showDeliveries}
          aria-controls={showDeliveries ? deliveriesId : undefined}
          onClick={() => { setShowDeliveries(!showDeliveries) }}
        >
          {showDeliveries ? 'Hide deliveries' : 'Show deliveries'}
          <For url={webhook.url} />
        </Button>
      </div>
      {showDeliveries && (
        <div id={deliveriesId}>
          <WebhookDeliveries appId={appId} webhookId={webhook.id} url={webhook.url} />
        </div>
      )}
    </section>
  )
}
