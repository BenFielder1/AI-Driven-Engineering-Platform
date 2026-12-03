import { describe, expect, it } from 'vitest'

import { formatCost, formatDateTime, formatDuration, formatNumber } from './format'

describe('FR-437 shared formatters', () => {
  it('formats numbers with grouping', () => {
    expect(formatNumber(1234567)).toBe(new Intl.NumberFormat().format(1234567))
  })

  it('formats cost in US dollars with two to four decimals', () => {
    expect(formatCost(0)).toBe('$0.00')
    expect(formatCost(1.5)).toBe('$1.50')
    expect(formatCost(0.12345)).toBe('$0.1235')
    expect(formatCost(1234.5)).toBe('$1,234.50')
  })

  it('formats a date-time as a medium date and short time', () => {
    const iso = '2026-03-04T05:06:07Z'
    expect(formatDateTime(iso)).toBe(
      new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(iso)),
    )
  })

  it('formats durations in ms, seconds and minutes', () => {
    expect(formatDuration(850)).toBe('850 ms')
    expect(formatDuration(12_400)).toBe('12.4 s')
    expect(formatDuration(185_000)).toBe('3 min 05 s')
  })

  it('keeps counting in minutes past an hour by default (the SDLC pages)', () => {
    expect(formatDuration(7_445_000)).toBe('124 min 05 s')
  })

  it('shows hours and minutes from an hour up with { hours: true } (the engine views)', () => {
    expect(formatDuration(850, { hours: true })).toBe('850 ms')
    expect(formatDuration(48_300, { hours: true })).toBe('48.3 s')
    expect(formatDuration(185_000, { hours: true })).toBe('3 min 05 s')
    expect(formatDuration(7_445_000, { hours: true })).toBe('2 h 04 min')
  })
})
