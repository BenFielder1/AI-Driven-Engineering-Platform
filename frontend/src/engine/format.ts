/**
 * Engine-only formatting for the engine views. The shared number, money, date-time and duration formatters live in
 * `src/lib/format.ts` (FR-437).
 */

const averageFormat = new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 })
/** Averages keep one decimal place ("1,234.5"). */
export const formatAverage = (n: number) => averageFormat.format(n)

const percentFormat = new Intl.NumberFormat(undefined, { style: 'percent', maximumFractionDigits: 1 })
/** 0.25 → "25%". */
export const formatRate = (rate: number) => percentFormat.format(rate)

/** A key from the data (`some_key`, `some-key`, `some.key`) as words: "Some key". For fallbacks only. */
export function humanise(key: string): string {
  const words = key.replace(/[_.-]+/g, ' ').trim()
  return words ? words.charAt(0).toUpperCase() + words.slice(1) : key
}

/** Prompt versions are bare numbers in the template front matter: show them as "v1". */
export const formatPromptVersion = (version: string) => (/^\d+$/.test(version) ? `v${version}` : version)

const relativeFormat = new Intl.RelativeTimeFormat(undefined, { numeric: 'auto' })
const relativeUnits: readonly [Intl.RelativeTimeFormatUnit, number][] = [
  ['year', 31_536_000],
  ['month', 2_592_000],
  ['week', 604_800],
  ['day', 86_400],
  ['hour', 3_600],
  ['minute', 60],
]

/** How long ago `iso` was: "3 hours ago", "yesterday", "just now". */
export function formatAge(iso: string, now: number = Date.now()): string {
  const seconds = Math.round((new Date(iso).getTime() - now) / 1000)
  for (const [unit, size] of relativeUnits) {
    if (Math.abs(seconds) >= size) {
      return relativeFormat.format(Math.trunc(seconds / size), unit)
    }
  }
  return 'just now'
}
