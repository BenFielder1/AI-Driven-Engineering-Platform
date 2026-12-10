import { useId, useRef, useState } from 'react'

import { ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { TextField } from '../../components/ui/text-field'
import { errorMessage, isApiError, type ErrorContext } from '../../lib/errors'
import { APP_WEBHOOK_EVENTS, APP_WEBHOOK_URL_MAX, orderedEvents, webhookEventsProblem, webhookUrlProblem } from './webhook-model'

export interface WebhookFormValues {
  url: string
  events: string[]
}

type FieldErrors = Partial<Record<keyof WebhookFormValues, string>>

/**
 * FR-498: a webhook's URL and events, checked as the API checks them before sending (https, port 443, no user name or
 * password, at least one event). A refused save shows the API's field errors beside the fields and anything else in a
 * summary; focus goes to the first invalid field, else the summary (WCAG 3.3.1). `onSubmit` throws to refuse.
 */
export function WebhookForm({
  label,
  initial = { url: '', events: [] },
  submitLabel,
  pendingLabel,
  errorTitle,
  errorContext,
  resetOnSuccess = false,
  onSubmit,
  onCancel,
}: {
  /** The form's accessible name, e.g. "Add a webhook". */
  label: string
  initial?: WebhookFormValues
  submitLabel: string
  pendingLabel: string
  errorTitle: string
  errorContext: ErrorContext
  resetOnSuccess?: boolean
  onSubmit: (values: WebhookFormValues) => Promise<void>
  onCancel?: () => void
}) {
  const ids = useId()
  const [url, setUrl] = useState(initial.url)
  const [events, setEvents] = useState<ReadonlySet<string>>(() => new Set(initial.events))
  const [errors, setErrors] = useState<FieldErrors>({})
  const [other, setOther] = useState<string | null>(null)
  const [pending, setPending] = useState(false)
  const summaryRef = useRef<HTMLDivElement>(null)

  const focusProblem = (found: FieldErrors) => {
    window.requestAnimationFrame(() => {
      const target = found.url
        ? document.getElementById(`${ids}-url`)
        : found.events
          ? document.getElementById(`${ids}-event-0`)
          : summaryRef.current
      target?.focus()
    })
  }

  const submit = async () => {
    const chosen = orderedEvents(events)
    const urlError = webhookUrlProblem(url)
    const eventsError = webhookEventsProblem(chosen)
    const found: FieldErrors = { ...(urlError ? { url: urlError } : {}), ...(eventsError ? { events: eventsError } : {}) }
    setErrors(found)
    setOther(null)
    if (urlError || eventsError) {
      focusProblem(found)
      return
    }
    setPending(true)
    try {
      await onSubmit({ url: url.trim(), events: chosen })
      if (resetOnSuccess) {
        setUrl('')
        setEvents(new Set())
      }
    } catch (error) {
      const fieldErrors: FieldErrors = {}
      const rest: string[] = []
      if (isApiError(error, 'VALIDATION')) {
        for (const [field, messages] of Object.entries(error.fieldErrors)) {
          const key = field.toLowerCase()
          if (key === 'url' || key === 'events') {
            fieldErrors[key] = messages.join(' ')
          } else {
            rest.push(messages.join(' '))
          }
        }
      }
      const shown = Object.keys(fieldErrors).length > 0
      setErrors(fieldErrors)
      setOther(shown ? (rest.length > 0 ? rest.join(' ') : null) : errorMessage(error, errorContext))
      focusProblem(fieldErrors)
    } finally {
      setPending(false)
    }
  }

  const eventsHintId = `${ids}-events-hint`
  const eventsErrorId = `${ids}-events-error`
  return (
    <form
      noValidate
      aria-label={label}
      className="flex flex-col gap-4"
      onSubmit={(e) => {
        e.preventDefault()
        void submit()
      }}
    >
      <div ref={summaryRef} tabIndex={-1} className="outline-none">
        {other && <ErrorSummary title={errorTitle} errors={[{ message: other }]} />}
      </div>
      <TextField
        id={`${ids}-url`}
        label="URL"
        hint="An https:// address on port 443 at a public host, such as https://example.com/hooks/tevrin."
        type="url"
        inputMode="url"
        autoComplete="off"
        spellCheck={false}
        maxLength={APP_WEBHOOK_URL_MAX}
        value={url}
        error={errors.url}
        onChange={(e) => {
          setUrl(e.target.value)
        }}
      />
      <fieldset className="flex flex-col gap-2" aria-describedby={errors.events ? `${eventsHintId} ${eventsErrorId}` : eventsHintId}>
        <legend className="text-sm font-medium">Events</legend>
        <p id={eventsHintId} className="text-sm text-muted-foreground">
          Choose what your software is told about. Each delivery names its run, and its gate for gate events.
        </p>
        {APP_WEBHOOK_EVENTS.map((event, i) => (
          <label key={event.value} className="flex items-start gap-2 text-sm">
            <input
              id={`${ids}-event-${String(i)}`}
              type="checkbox"
              className="mt-0.5 size-4 accent-primary"
              aria-invalid={errors.events ? true : undefined}
              checked={events.has(event.value)}
              onChange={(e) => {
                const next = new Set(events)
                if (e.target.checked) {
                  next.add(event.value)
                } else {
                  next.delete(event.value)
                }
                setEvents(next)
              }}
            />
            <span>
              <code className="font-mono">{event.value}</code>
              <span className="text-muted-foreground">: {event.label}</span>
            </span>
          </label>
        ))}
        {errors.events && (
          <p id={eventsErrorId} className="text-sm text-destructive">
            {errors.events}
          </p>
        )}
      </fieldset>
      <div className="flex flex-wrap gap-2">
        <Button type="submit" pending={pending} pendingLabel={pendingLabel}>
          {submitLabel}
        </Button>
        {onCancel && (
          <Button variant="secondary" onClick={onCancel}>
            Cancel
          </Button>
        )}
      </div>
    </form>
  )
}
