import { useSyncExternalStore } from 'react'

import type { ThemePreference } from './theme'

/**
 * FR-590 (1.1.0): the user's appearance preferences (theme, timeline verbosity, time zone) follow them between browsers
 * through `GET/PUT /api/me/preferences`. The browser keeps its own copy as a cache (localStorage, so the theme applies
 * before first paint), and the server's value wins once it has loaded (the app shell's `PreferenceSync`).
 *
 * This module is the browser side, shared by the SDLC pages and the engine UI (which may not import src/features):
 * - a choice made outside Settings (the ⌘K theme commands, the run timeline's Summary/Detailed toggle) is announced
 *   here, so the signed-in shell can save it;
 * - the timeline verbosity store, which the shell updates when the server's value loads.
 */

export type TimelineVerbosity = 'summary' | 'detailed'

/** A preference the user chose in this browser. */
export type ChosenPreference = { theme: ThemePreference } | { timelineVerbosity: TimelineVerbosity }

const choiceListeners = new Set<(choice: ChosenPreference) => void>()

/** Tells the listeners (the signed-in shell) that the user chose a preference here. */
export function announcePreferenceChoice(choice: ChosenPreference): void {
  choiceListeners.forEach((listener) => {
    listener(choice)
  })
}

/** Listens for choices made in this browser; returns the unsubscribe function. */
export function onPreferenceChoice(listener: (choice: ChosenPreference) => void): () => void {
  choiceListeners.add(listener)
  return () => {
    choiceListeners.delete(listener)
  }
}

// ---- Timeline verbosity (FR-570, FR-590) ------------------------------------------------------------------------

/** FR-570: the run timeline's verbosity, cached per browser profile like the theme (`tevrin.theme`). */
export const TIMELINE_VERBOSITY_STORAGE_KEY = 'tevrin.engine.timeline-verbosity'

let memoryVerbosity: TimelineVerbosity | null = null
const verbosityListeners = new Set<() => void>()

export function isTimelineVerbosity(value: unknown): value is TimelineVerbosity {
  return value === 'summary' || value === 'detailed'
}

/** The cached verbosity (`detailed` by default). */
export function readTimelineVerbosity(): TimelineVerbosity {
  try {
    return globalThis.localStorage.getItem(TIMELINE_VERBOSITY_STORAGE_KEY) === 'summary' ? 'summary' : 'detailed'
  } catch {
    return memoryVerbosity ?? 'detailed'
  }
}

/**
 * Stores the verbosity in this browser. `announce` (default true) tells the shell the user chose it, so it is saved
 * to the account; the shell passes false when it applies the server's value.
 */
export function setTimelineVerbosity(next: TimelineVerbosity, { announce = true }: { announce?: boolean } = {}): void {
  try {
    globalThis.localStorage.setItem(TIMELINE_VERBOSITY_STORAGE_KEY, next)
  } catch {
    memoryVerbosity = next
  }
  verbosityListeners.forEach((listener) => {
    listener()
  })
  if (announce) {
    announcePreferenceChoice({ timelineVerbosity: next })
  }
}

function subscribeVerbosity(listener: () => void): () => void {
  verbosityListeners.add(listener)
  return () => {
    verbosityListeners.delete(listener)
  }
}

/** The verbosity, following changes from Settings → Appearance and from the server. Server render: `detailed`. */
export function useTimelineVerbosity(): [TimelineVerbosity, (next: TimelineVerbosity) => void] {
  const value = useSyncExternalStore(subscribeVerbosity, readTimelineVerbosity, () => 'detailed' as const)
  return [value, setTimelineVerbosity]
}

// ---- Time zone (FR-590) -----------------------------------------------------------------------------------------

/** FR-590: the chosen IANA time zone, cached per browser like the theme; absent means the browser's own zone. */
export const TIME_ZONE_STORAGE_KEY = 'tevrin.time-zone'

let memoryTimeZone: string | null = null
let memoryTimeZoneSet = false
const timeZoneListeners = new Set<() => void>()

/** The cached time zone, or null for the browser's own (also when the cached id isn't one this runtime knows). */
export function readDisplayTimeZone(): string | null {
  let stored: string | null
  try {
    stored = globalThis.localStorage.getItem(TIME_ZONE_STORAGE_KEY)
  } catch {
    stored = memoryTimeZoneSet ? memoryTimeZone : null
  }
  return stored && isValidTimeZone(stored) ? stored : null
}

/** Stores the zone dates are shown in (null: the browser's own) and re-renders every `useDisplayTimeZone` reader. */
export function setDisplayTimeZone(timeZone: string | null): void {
  const next = timeZone && isValidTimeZone(timeZone) ? timeZone : null
  try {
    if (next) {
      globalThis.localStorage.setItem(TIME_ZONE_STORAGE_KEY, next)
    } else {
      globalThis.localStorage.removeItem(TIME_ZONE_STORAGE_KEY)
    }
  } catch {
    memoryTimeZone = next
    memoryTimeZoneSet = true
  }
  timeZoneListeners.forEach((listener) => {
    listener()
  })
}

function subscribeTimeZone(listener: () => void): () => void {
  timeZoneListeners.add(listener)
  return () => {
    timeZoneListeners.delete(listener)
  }
}

/** The zone dates are shown in (null: the browser's), re-rendering when Settings or the account changes it. */
export function useDisplayTimeZone(): string | null {
  return useSyncExternalStore(subscribeTimeZone, readDisplayTimeZone, () => null)
}

/**
 * Sign-out: the per-user preferences cached in this browser go back to their defaults, so the next person doesn't see
 * the last one's verbosity or time zone. The theme stays: it is also this browser's own choice (public pages).
 */
export function resetUserPreferenceCache(): void {
  setTimelineVerbosity('detailed', { announce: false })
  setDisplayTimeZone(null)
}

/** This browser's IANA time zone (e.g. `Europe/London`), or UTC when the runtime can't say. */
export function browserTimeZone(): string {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'
  } catch {
    return 'UTC'
  }
}

/** Every IANA time zone the runtime knows, sorted; always includes the browser's own and UTC. */
export function supportedTimeZones(): string[] {
  let zones: string[]
  try {
    zones = Intl.supportedValuesOf('timeZone')
  } catch {
    zones = []
  }
  return [...new Set([...zones, browserTimeZone(), 'UTC'])].sort((a, b) => a.localeCompare(b))
}

/** Whether the runtime accepts `zone` as a time zone. */
export function isValidTimeZone(zone: string): boolean {
  try {
    new Intl.DateTimeFormat(undefined, { timeZone: zone })
    return true
  } catch {
    return false
  }
}
