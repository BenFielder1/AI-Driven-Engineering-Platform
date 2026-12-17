import { useId, useMemo, useState } from 'react'

import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { SelectField } from '../../components/ui/select-field'
import { ErrorState, LoadingState, PageHeader } from '../../components/ui/states'
import { THEME_OPTIONS } from '../../components/ui/theme-selector'
import { errorMessage } from '../../lib/errors'
import { setDisplayTimeZone } from '../../lib/format'
import { setThemePreference } from '../../lib/theme'
import { browserTimeZone, setTimelineVerbosity, supportedTimeZones, type TimelineVerbosity } from '../../lib/user-preferences'
import { cn } from '../../lib/utils'
import { useMyPreferences, useSavePreferences, type UserPreferences } from './settings-api'

const VERBOSITY_OPTIONS: readonly { value: TimelineVerbosity; label: string; description: string }[] = [
  { value: 'detailed', label: 'Detailed', description: 'Every entry: agent turns, tool calls, transitions and more.' },
  { value: 'summary', label: 'Summary', description: 'Stage entries, gates, artefact versions and failures only.' },
]

/** A labelled set of native radios, each option a tile (`rounded-lg`, at least 40 px high). */
function ChoiceGroup<T extends string>({
  legend,
  hint,
  options,
  value,
  onChange,
}: {
  legend: string
  hint?: string
  options: readonly { value: T; label: string; description?: string; icon?: (typeof THEME_OPTIONS)[number]['icon'] }[]
  value: T
  onChange: (value: T) => void
}) {
  const name = useId()
  const hintId = hint ? `${name}-hint` : undefined
  return (
    <fieldset className="flex flex-col gap-2" aria-describedby={hintId}>
      <legend className="mb-1 text-sm font-medium">{legend}</legend>
      {hint && (
        <p id={hintId} className="-mt-1 mb-1 text-sm text-muted-foreground">
          {hint}
        </p>
      )}
      <div className="grid gap-2 sm:grid-cols-3">
        {options.map((option) => {
          const descId = option.description ? `${name}-${option.value}-desc` : undefined
          return (
            <label
              key={option.value}
              className={cn(
                'flex min-h-10 cursor-pointer items-start gap-3 rounded-lg border border-border bg-background p-3 text-sm transition-colors',
                'has-checked:border-primary/60 has-checked:bg-primary/10 has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-ring',
              )}
            >
              <input
                type="radio"
                name={name}
                value={option.value}
                checked={value === option.value}
                aria-describedby={descId}
                className="mt-0.5 size-4 accent-primary"
                onChange={() => {
                  onChange(option.value)
                }}
              />
              <span className="flex flex-col gap-0.5">
                <span className="flex items-center gap-1.5 font-medium">
                  {option.icon && <option.icon aria-hidden className="size-4" />}
                  {option.label}
                </span>
                {option.description && (
                  <span id={descId} className="text-muted-foreground">
                    {option.description}
                  </span>
                )}
              </span>
            </label>
          )
        })}
      </div>
    </fieldset>
  )
}

function AppearanceForm({ preferences }: { preferences: UserPreferences }) {
  const save = useSavePreferences()
  const [status, setStatus] = useState<{ tone: 'success' | 'error'; text: string } | null>(null)
  // What the form shows: the account's values, updated at once on a change (and again when the account's values change).
  const [values, setValues] = useState(preferences)
  const [loaded, setLoaded] = useState(preferences)
  if (loaded !== preferences) {
    setLoaded(preferences)
    setValues(preferences)
  }
  const zones = useMemo(() => supportedTimeZones(), [])
  const browserZone = useMemo(() => browserTimeZone(), [])

  const change = (patch: Partial<UserPreferences>, what: string) => {
    // All three values go with every save, so two quick changes can't undo each other.
    const next = { ...values, ...patch }
    setValues(next)
    setStatus(null)
    save.mutate(next, {
      onSuccess: (saved) => {
        // null: a newer change superseded this one; its own answer says how it went.
        if (saved !== null) {
          setStatus({ tone: 'success', text: `${what} saved. It follows you to other browsers.` })
        }
      },
      onError: (error) => {
        setStatus({ tone: 'error', text: `${what} applies in this browser only: it wasn't saved to your account. ${errorMessage(error)}` })
      },
    })
  }

  return (
    <>
      <section aria-labelledby="theme-title" className={cn(panelClass, 'flex flex-col gap-6 p-4')}>
        <h2 id="theme-title" className="text-lg">
          Display
        </h2>
        <ChoiceGroup
          legend="Theme"
          hint="System follows your device's light or dark setting."
          options={THEME_OPTIONS}
          value={values.theme}
          onChange={(theme) => {
            // Applied at once (and cached for the next page load), then saved to the account.
            setThemePreference(theme, { announce: false })
            change({ theme }, 'Theme')
          }}
        />
        <ChoiceGroup
          legend="Run timeline"
          hint="How much a run's timeline shows at first. You can switch it on the timeline too."
          options={VERBOSITY_OPTIONS}
          value={values.timelineVerbosity}
          onChange={(timelineVerbosity) => {
            setTimelineVerbosity(timelineVerbosity, { announce: false })
            change({ timelineVerbosity }, 'Timeline detail')
          }}
        />
        <SelectField
          label="Time zone"
          hint="Dates and times are shown in this zone."
          className="max-w-md"
          value={values.timeZone ?? ''}
          onChange={(event) => {
            const timeZone = event.currentTarget.value || null
            setDisplayTimeZone(timeZone)
            change({ timeZone }, 'Time zone')
          }}
        >
          <option value="">{`This browser's time zone (${browserZone})`}</option>
          {zones.map((zone) => (
            <option key={zone} value={zone}>
              {zone.replaceAll('_', ' ')}
            </option>
          ))}
        </SelectField>
      </section>
      <div role={status?.tone === 'error' ? 'alert' : 'status'} aria-live={status?.tone === 'error' ? 'assertive' : 'polite'}>
        {status && (
          <Alert tone={status.tone} title={status.tone === 'success' ? 'Saved' : 'Not saved'}>
            <p>{status.text}</p>
          </Alert>
        )}
      </div>
    </>
  )
}

/**
 * /settings/appearance (FR-590, D-1.1.0-20): theme (System, Light, Dark), the run timeline's verbosity and the time zone,
 * saved to the account (PUT /api/me/preferences) so they follow the user between browsers. The theme left the user
 * menu; the ⌘K theme commands and the public pages' own control stay.
 */
export function AppearancePage() {
  const preferences = useMyPreferences()
  let body
  if (preferences.isPending) {
    body = <LoadingState label="Loading your preferences…" />
  } else if (preferences.isError) {
    body = <ErrorState error={preferences.error} title="Your preferences couldn't load" onRetry={() => void preferences.refetch()} />
  } else {
    body = <AppearanceForm preferences={preferences.data} />
  }
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Appearance" description="How Tevrin looks for you, in every browser you sign in to." />
      {body}
    </div>
  )
}
