import { readDisplayTimeZone } from './user-preferences'

/**
 * FR-437: the shared number, money, time and duration formatters. Defined once here and used by both the SDLC pages
 * (`src/features`) and the engine views (`src/engine`).
 */

const numberFormat = new Intl.NumberFormat()
/** "1,234". */
export const formatNumber = (n: number) => numberFormat.format(n)

const costFormat = new Intl.NumberFormat('en-US', {
  style: 'currency',
  currency: 'USD',
  minimumFractionDigits: 2,
  maximumFractionDigits: 4,
})
/**
 * USD cost of a run (D15: an estimate from the catalog's prices). FR-602: a model with no price has no cost: show
 * "Cost unknown" (`usageCostText` in src/components/shared/run-usage.tsx), never $0.00.
 */
export const formatCost = (usd: number) => costFormat.format(usd)

const percentFormat = new Intl.NumberFormat('en-US', { style: 'percent', maximumFractionDigits: 1 })
/**
 * FR-605: a share from 0 to 1 as a percentage ("76.9%"). 100% and 0% only when exactly all or none: a share that would
 * round to them reads ">99.9%" or "<0.1%".
 */
export function formatPercent(share: number): string {
  if (share > 0 && share < 0.0005) {
    return '<0.1%'
  }
  if (share < 1 && share >= 0.9995) {
    return '>99.9%'
  }
  return percentFormat.format(share)
}

const dateTimeFormats = new Map<string, Intl.DateTimeFormat>()

function dateTimeFormatFor(timeZone: string | null): Intl.DateTimeFormat {
  const key = timeZone ?? ''
  let format = dateTimeFormats.get(key)
  if (!format) {
    try {
      format = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', ...(timeZone ? { timeZone } : {}) })
    } catch {
      // An id this runtime doesn't know: the browser's own zone.
      format = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })
    }
    dateTimeFormats.set(key, format)
  }
  return format
}

/**
 * A medium date and short time in the viewer's locale, in the time zone they chose (FR-590: Settings → Appearance,
 * cached in this browser; `readDisplayTimeZone`), or `timeZone` when given. Components that must re-render when the
 * zone changes read it with `useDisplayTimeZone()` or render `<DateTime>` (src/components/shared/date-time.tsx).
 */
export const formatDateTime = (iso: string, timeZone: string | null = readDisplayTimeZone()) =>
  dateTimeFormatFor(timeZone).format(new Date(iso))

/** FR-590: re-exported for the formatters' callers; the store lives in src/lib/user-preferences.ts. */
export { setDisplayTimeZone, useDisplayTimeZone } from './user-preferences'

export interface FormatDurationOptions {
  /**
   * Show an hour or more as hours and minutes ("2 h 04 min", the engine views). Off by default: the SDLC pages keep
   * counting in minutes ("124 min 05 s").
   */
  hours?: boolean
}

/** "850 ms", "48.3 s", "3 min 05 s"; with `hours`, "2 h 04 min" from an hour up. */
export function formatDuration(ms: number, { hours = false }: FormatDurationOptions = {}): string {
  if (ms < 1000) {
    return `${String(Math.round(ms))} ms`
  }
  const seconds = ms / 1000
  if (seconds < 60) {
    return `${seconds.toFixed(1)} s`
  }
  const whole = Math.round(seconds)
  if (!hours || whole < 3600) {
    return `${String(Math.floor(whole / 60))} min ${String(whole % 60).padStart(2, '0')} s`
  }
  const minutes = Math.round(whole / 60)
  return `${String(Math.floor(minutes / 60))} h ${String(minutes % 60).padStart(2, '0')} min`
}
