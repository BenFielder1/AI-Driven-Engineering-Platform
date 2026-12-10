import type { UseQueryResult } from '@tanstack/react-query'
import { useId, useRef, useState } from 'react'
import { toast } from 'sonner'

import { Alert, ErrorSummary } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { TextField } from '../../components/ui/text-field'
import { errorMessage, isApiError } from '../../lib/errors'
import { keyedElement } from '../../lib/focus-target'
import { formatDateTime } from '../../lib/format'
import { useRemoveAppPackSecret, useSaveAppPackSecret, type AppPackSecret } from './access-api'
import { newHosts, SECRET_VALUE_MAX, SECRET_VALUE_MIN, secretStateLabel, secretStateTones, secretValueProblem } from './access-model'

const providerCopy: Record<'either' | 'consumer', string> = {
  consumer: 'Required: your app must give its own value. Runs are refused until it is set.',
  either: 'Optional: your value is used when you give one; otherwise the publisher’s is.',
}

const actionKey = (name: string) => `secret-action:${name}`

/**
 * FR-523: give or replace a value, and confirm the hosts it is sent to. The value is a password field that starts empty,
 * goes straight into the request (never the query or mutation cache, the URL or storage) and is cleared once saved.
 * With a value stored, the field may stay empty to confirm the hosts only. Save stays disabled until every host listed
 * is ticked, as the API wants exactly those (`confirmHosts`).
 */
function SecretValueForm({
  appId,
  slug,
  secret,
  onDone,
}: {
  appId: string
  slug: string
  secret: AppPackSecret
  onDone: () => void
}) {
  const { save, pending } = useSaveAppPackSecret(appId, slug)
  const ids = useId()
  const [value, setValue] = useState('')
  const [ticked, setTicked] = useState<ReadonlySet<string>>(() => new Set())
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [other, setOther] = useState<string | null>(null)
  const stored = secret.state !== 'not_set'
  const added = new Set(newHosts(secret))
  const allTicked = secret.hosts.every((h) => ticked.has(h))

  /** Fields this form shows errors beside; any other field's error goes to the summary. */
  const shownFields = new Set(['value', 'confirmHosts'])
  const summaryRef = useRef<HTMLDivElement>(null)

  /** WCAG 3.3.1: after a refused save, focus the first invalid field, else the summary, so it is announced. */
  const focusProblem = (found: Record<string, string>, summary: boolean) => {
    window.requestAnimationFrame(() => {
      const target = found.value
        ? document.getElementById(`${ids}-value`)
        : found.confirmHosts !== undefined
          ? document.getElementById(`${ids}-host-${String(Math.max(0, secret.hosts.findIndex((h) => !ticked.has(h))))}`)
          : summary
            ? summaryRef.current
            : null
      target?.focus()
    })
  }

  const submit = async () => {
    const problem = value === '' && stored ? null : secretValueProblem(value)
    const found: Record<string, string> = problem ? { value: problem } : {}
    setErrors(found)
    setOther(null)
    if (problem || !allTicked) {
      focusProblem(found, false)
      return
    }
    try {
      await save(secret.name, value === '' ? null : value, secret.hosts)
      setValue('')
      toast.success(`${secret.name} saved.`)
      onDone()
    } catch (error) {
      if (isApiError(error) && Object.keys(error.fieldErrors).length > 0) {
        const entries = Object.entries(error.fieldErrors).map(([f, m]) => [f, m[0] ?? ''] as const)
        const fieldErrors = Object.fromEntries(entries.filter(([f]) => shownFields.has(f)))
        const rest = entries.filter(([f]) => !shownFields.has(f)).map(([, m]) => m)
        setErrors(fieldErrors)
        if (rest.length > 0) {
          setOther(`${rest.join(' ')} Reload the page to see the latest.`)
        }
        focusProblem(fieldErrors, rest.length > 0)
        return
      }
      setOther(errorMessage(error, 'appPackSecret'))
      focusProblem({}, true)
    }
  }

  return (
    <form
      noValidate
      aria-label={`Value of ${secret.name}`}
      className="flex flex-col gap-3 rounded-lg border border-border p-3"
      onSubmit={(e) => {
        e.preventDefault()
        void submit()
      }}
    >
      <div ref={summaryRef} tabIndex={-1} className="outline-none">
        {other && <ErrorSummary title={`We couldn't save ${secret.name}`} errors={[{ message: other }]} />}
      </div>
      <TextField
        id={`${ids}-value`}
        label={stored ? `New value for ${secret.name} (optional)` : `Value of ${secret.name}`}
        hint={
          stored
            ? `Leave it empty to keep the stored value and only confirm the hosts. A new value is ${String(SECRET_VALUE_MIN)} or more characters, and is never shown again.`
            : `${String(SECRET_VALUE_MIN)} or more characters. Stored encrypted and never shown again. You see only its last 4 characters.`
        }
        type="password"
        autoComplete="new-password"
        spellCheck={false}
        maxLength={SECRET_VALUE_MAX}
        value={value}
        error={errors.value}
        onChange={(e) => {
          setValue(e.target.value)
        }}
      />
      <fieldset className="flex flex-col gap-2" aria-describedby={`${ids}-hosts-hint`}>
        <legend className="text-sm font-medium">Send this value only to</legend>
        <p id={`${ids}-hosts-hint`} className="text-sm text-muted-foreground">
          {secret.hosts.length === 0 ? 'It isn’t sent to any host now.' : 'Tick every host to confirm the workflow may send your value there.'}
        </p>
        {secret.hosts.map((host, i) => (
          <label key={host} className="flex items-center gap-2 text-sm">
            <input
              id={`${ids}-host-${String(i)}`}
              type="checkbox"
              className="size-4 accent-primary"
              checked={ticked.has(host)}
              onChange={(e) => {
                const next = new Set(ticked)
                if (e.target.checked) {
                  next.add(host)
                } else {
                  next.delete(host)
                }
                setTicked(next)
              }}
            />
            <code className="font-mono">{host}</code>
            {stored && added.has(host) && <span className="text-muted-foreground">(new)</span>}
          </label>
        ))}
        {errors.confirmHosts && <p className="text-sm text-destructive">{errors.confirmHosts}</p>}
      </fieldset>
      {!allTicked && (
        <p id={`${ids}-save-hint`} className="text-sm text-muted-foreground">
          Tick every host to save.
        </p>
      )}
      <div className="flex flex-wrap gap-2">
        <Button type="submit" disabled={!allTicked} aria-describedby={allTicked ? undefined : `${ids}-save-hint`} pending={pending} pendingLabel="Saving…">
          Save value
        </Button>
        <Button
          variant="secondary"
          onClick={() => {
            setValue('')
            onDone()
          }}
        >
          Cancel
        </Button>
      </div>
    </form>
  )
}

const actionLabel: Record<AppPackSecret['state'], string> = {
  not_set: 'Give a value',
  set: 'Replace value',
  needs_confirming: 'Confirm hosts',
}

/** FR-523: one secret: who provides it, where it goes, its state, and give, replace, confirm or remove. */
function SecretRow({
  appId,
  slug,
  secret,
  onRemove,
}: {
  appId: string
  slug: string
  secret: AppPackSecret
  onRemove: (secret: AppPackSecret) => void
}) {
  const [editing, setEditing] = useState(false)
  const actionRef = useRef<HTMLButtonElement>(null)
  const added = newHosts(secret)
  const provider = secret.providedBy === 'publisher' ? null : providerCopy[secret.providedBy]
  return (
    <li className="flex flex-col gap-2 p-3 text-sm">
      <div className="flex flex-wrap items-center gap-2">
        <code className="font-mono">{secret.name}</code>
        <Badge tone={secretStateTones[secret.state]}>{secretStateLabel(secret)}</Badge>
      </div>
      {secret.description && <p>{secret.description}</p>}
      {provider && <p className="text-muted-foreground">{provider}</p>}
      <p className="text-muted-foreground">
        {secret.hosts.length > 0 ? `Sent only to ${secret.hosts.join(', ')}.` : 'Not sent to any host.'}
        {secret.updatedAt && (
          <>
            {' '}
            Saved <time dateTime={secret.updatedAt}>{formatDateTime(secret.updatedAt)}</time>.
          </>
        )}
      </p>
      {secret.state === 'needs_confirming' && (
        <Alert tone="warning" title="Needs confirming">
          <p>
            The latest version also sends it to {added.join(', ')}. Runs on that version are refused until you confirm the
            hosts.
          </p>
        </Alert>
      )}
      {editing ? (
        <SecretValueForm
          appId={appId}
          slug={slug}
          secret={secret}
          onDone={() => {
            setEditing(false)
            window.requestAnimationFrame(() => actionRef.current?.focus())
          }}
        />
      ) : (
        <div className="flex flex-wrap gap-2">
          <Button
            ref={actionRef}
            variant="secondary"
            data-focus-key={actionKey(secret.name)}
            aria-label={`${actionLabel[secret.state]}: ${secret.name}`}
            onClick={() => {
              setEditing(true)
            }}
          >
            {actionLabel[secret.state]}
          </Button>
          {secret.state !== 'not_set' && (
            <Button
              variant="ghost"
              aria-label={`Remove the value of ${secret.name}`}
              onClick={() => {
                onRemove(secret)
              }}
            >
              Remove value
            </Button>
          )}
        </div>
      )}
    </li>
  )
}

/**
 * FR-523: a granted workflow's `either` and `consumer` secrets on the app's Access page, with their description, the hosts
 * the latest version sends each to, and their state (not set, set with the last 4 characters, needs confirming).
 */
export function GrantSecrets({
  appId,
  slug,
  title,
  secrets,
}: {
  appId: string
  slug: string
  title: string
  /** Undefined until the page knows the grant (shown as loading). */
  secrets: UseQueryResult<AppPackSecret[]> | undefined
}) {
  const remove = useRemoveAppPackSecret(appId, slug)
  const [removing, setRemoving] = useState<AppPackSecret | null>(null)
  const container = useRef<HTMLUListElement>(null)
  const fallback = useRef<HTMLElement | null>(null)

  let body
  if (secrets === undefined || secrets.isPending) {
    body = <LoadingState label={`Loading the secrets of ${title}…`} />
  } else if (secrets.isError) {
    body = <ErrorState error={secrets.error} context="appPackSecret" onRetry={() => void secrets.refetch()} title="The secrets couldn't load" />
  } else if (secrets.data.length === 0) {
    body = <p className="text-sm text-muted-foreground">It needs no values from you: the publisher provides its secrets.</p>
  } else {
    body = (
      <ul ref={container} aria-label={`Secrets of ${title}`} className="flex flex-col divide-y divide-border/60 rounded-lg border border-border">
        {secrets.data.map((s) => (
          <SecretRow key={s.name} appId={appId} slug={slug} secret={s} onRemove={setRemoving} />
        ))}
      </ul>
    )
  }

  return (
    <div className="flex flex-col gap-2">
      <h3 className="text-base">Secrets</h3>
      {body}
      <ConfirmDialog
        open={removing !== null}
        fallbackFocusRef={fallback}
        title={removing ? `Remove the value of ${removing.name}?` : ''}
        confirmLabel="Remove value"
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
          const name = removing.name
          remove.mutate(name, {
            onSuccess: () => {
              // The Remove button goes with the value: focus moves to the secret's main action.
              fallback.current = keyedElement(container.current, actionKey(name))
              setRemoving(null)
              toast.success(`The value of ${name} was removed.`)
            },
            onError: (error) => {
              setRemoving(null)
              toast.error(errorMessage(error, 'appPackSecret'))
            },
          })
        }}
      >
        {removing?.providedBy === 'consumer'
          ? `Runs of ${title} are refused until you give a new value.`
          : `Runs of ${title} use the publisher’s value until you give a new one.`}
      </ConfirmDialog>
    </div>
  )
}
