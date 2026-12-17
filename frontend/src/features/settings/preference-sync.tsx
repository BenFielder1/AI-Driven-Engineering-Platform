import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef } from 'react'
import { toast } from 'sonner'

import { errorMessage } from '../../lib/errors'
import { readThemePreference, setThemePreference } from '../../lib/theme'
import {
  onPreferenceChoice,
  readDisplayTimeZone,
  readTimelineVerbosity,
  setDisplayTimeZone,
  setTimelineVerbosity,
  type ChosenPreference,
} from '../../lib/user-preferences'
import { preferencesKeys, savePreferences, useMyPreferences, type PreferenceValues } from './settings-api'

type Choices = Partial<PreferenceValues>

/**
 * FR-590 (1.1.0), rendered once by the signed-in shell: the user's saved preferences follow them between browsers.
 *
 * - This browser's copy (localStorage: theme, timeline verbosity, time zone) applies before first paint, so there is no
 *   flash. Once the account's values load, they win and are cached for the next load.
 * - A choice made here outside Settings (the ⌘K theme commands, the run timeline's toggle) is newer than anything the
 *   server has: it is kept over the server's value and saved, also when it was made before the preferences loaded.
 * - First load after the upgrade (`updatedAt` null: the user never saved preferences): what this browser cached before
 *   1.1.0 (a dark theme, summary timeline, a time zone) is kept over the defaults and saved once.
 */
export function PreferenceSync() {
  const queryClient = useQueryClient()
  const preferences = useMyPreferences()
  const data = preferences.data
  // Choices made in this browser that the account doesn't have yet.
  const unsaved = useRef<Choices>({})
  // The one-off adoption of this browser's cached values when the account has none saved.
  const adopted = useRef(false)

  const save = useCallback((choices: Choices) => {
    savePreferences(queryClient, choices)
      .then((saved) => {
        if (saved) {
          // Confirmed: forget the choices the answer carries (a newer one stays until its own answer).
          unsaved.current = Object.fromEntries(
            Object.entries(unsaved.current).filter(([key, value]) => saved[key as keyof Choices] !== value),
          )
        }
      })
      .catch((error: unknown) => {
        toast.error(`Your choice applies in this browser only: it wasn't saved to your account. ${errorMessage(error)}`)
      })
  }, [queryClient])

  useEffect(() => {
    if (!data) {
      return
    }
    const local = unsaved.current
    if (data.updatedAt === null && !adopted.current) {
      adopted.current = true
      const cached: Choices = { theme: readThemePreference(), timelineVerbosity: readTimelineVerbosity(), timeZone: readDisplayTimeZone() }
      for (const key of ['theme', 'timelineVerbosity', 'timeZone'] as const) {
        if (local[key] === undefined && cached[key] !== data[key]) {
          Object.assign(local, { [key]: cached[key] })
        }
      }
    }
    if (local.theme === undefined && readThemePreference() !== data.theme) {
      setThemePreference(data.theme, { announce: false })
    }
    if (local.timelineVerbosity === undefined && readTimelineVerbosity() !== data.timelineVerbosity) {
      setTimelineVerbosity(data.timelineVerbosity, { announce: false })
    }
    if (local.timeZone === undefined && readDisplayTimeZone() !== data.timeZone) {
      setDisplayTimeZone(data.timeZone)
    }
    // A choice made before the preferences loaded, or that differs from what just arrived: save it now.
    const pending = (Object.keys(local) as (keyof Choices)[]).filter((key) => local[key] !== data[key])
    if (pending.length > 0) {
      save(Object.fromEntries(pending.map((key) => [key, local[key]])))
    }
  }, [data, save])

  useEffect(
    () =>
      onPreferenceChoice((choice: ChosenPreference) => {
        Object.assign(unsaved.current, choice)
        if (queryClient.getQueryData(preferencesKeys.all)) {
          save(choice)
        }
        // Not loaded yet: kept in `unsaved`, applied over the server's value and saved when it arrives.
      }),
    [queryClient, save],
  )

  return null
}
