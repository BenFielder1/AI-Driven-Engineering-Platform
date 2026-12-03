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
/** Estimated USD cost of a run (D15: an estimate from configured prices; unpriced models cost $0.00). */
export const formatCost = (usd: number) => costFormat.format(usd)

const dateTimeFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' })
/** A medium date and short time in the viewer's locale. */
export const formatDateTime = (iso: string) => dateTimeFormat.format(new Date(iso))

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
