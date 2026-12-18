import { render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { mockUsage, workedExampleUsage } from '../../mocks/handlers/usage'
import { formatPercent } from '../../lib/format'
import { THEMES, axeViolations, setTheme } from '../../test/axe'
import { COST_UNKNOWN, RunUsage, cachedShareText, totalCostText, usageCostText, usageFacts, usageRows } from './run-usage'

/** The value of a description list term. */
function valueOf(term: string): string | null {
  const dt = screen.getByText(term, { selector: 'dt' })
  return dt.nextElementSibling?.textContent ?? null
}

afterEach(() => {
  setTheme('light')
})

describe('FR-605: the shared run usage', () => {
  it('FR605_split_shown: the full form splits §4.134’s worked example into uncached, cached and written input', () => {
    render(<RunUsage usage={workedExampleUsage} />)
    const list = screen.getByTestId('run-usage')
    expect(list.tagName).toBe('DL')
    expect(valueOf('Input tokens')).toBe('520,000')
    expect(valueOf('Uncached input')).toBe('20,000')
    expect(valueOf('Read from cache')).toBe('400,000')
    expect(valueOf('Written to cache')).toBe('100,000')
    expect(valueOf('Output tokens')).toBe('5,000')
    expect(valueOf('Cost')).toBe('$0.38')
  })

  it('FR605_cached_share: the cached share reads as a percentage, in the full and the compact form', () => {
    render(<RunUsage usage={workedExampleUsage} />)
    expect(valueOf('Cached share')).toBe('76.9%')
    const { container } = render(<RunUsage usage={workedExampleUsage} variant="compact" />)
    expect(container).toHaveTextContent('520,000 / 5,000')
    expect(within(container).getByText('76.9% of input from cache')).toBeInTheDocument()
    expect(cachedShareText(null)).toBeNull()
  })

  it('FR605_cost_unknown: a model with no price reads "Cost unknown", never $0.00 (FR-602)', () => {
    const usage = mockUsage(1_200, 800, null)
    render(<RunUsage usage={usage} />)
    expect(screen.getByTestId('run-usage-cost')).toHaveTextContent(COST_UNKNOWN)
    expect(screen.getByTestId('run-usage')).not.toHaveTextContent('$0.00')
    expect(usageCostText(null)).toBe('Cost unknown')
    expect(usageCostText(0)).toBe('$0.00')
    expect(usageFacts(usage)).toContain('Cost unknown')
  })

  it('FR605_header_note: a total leaving out unknown runs reads "≥ $x" with a note, or "Cost unknown" when nothing was priced', () => {
    expect(totalCostText(0.38, 0)).toEqual({ value: '$0.38', note: null })
    expect(totalCostText(0.38, 1)).toEqual({ value: '≥ $0.38', note: 'Includes 1 run with unknown cost' })
    expect(totalCostText(0, 3)).toEqual({ value: 'Cost unknown', note: 'Includes 3 runs with unknown cost' })
  })

  it('FR605_budgets_unchanged: total tokens count every input token (cached and written included) plus output', () => {
    const total = usageRows(workedExampleUsage).find((r) => r.term === 'Total tokens')
    expect(total?.value).toBe('525,000')
  })

  it('FR605_not_recorded: a run before 1.1.0 (no split) says so instead of showing 0', () => {
    render(<RunUsage usage={{ ...workedExampleUsage, uncachedInputTokens: 520_000, cachedInputTokens: null, cacheWriteTokens: null, cachedShare: null }} />)
    expect(valueOf('Uncached input')).toBe('Not recorded')
    expect(valueOf('Read from cache')).toBe('Not recorded')
    expect(valueOf('Cached share')).toBe('Not recorded')
  })

  it('FR605_percent_edges: 100% and 0% only when exactly all or none', () => {
    expect(formatPercent(1)).toBe('100%')
    expect(formatPercent(0)).toBe('0%')
    expect(formatPercent(0.99996)).toBe('>99.9%')
    expect(formatPercent(0.9995)).toBe('>99.9%')
    expect(formatPercent(0.00004)).toBe('<0.1%')
    expect(formatPercent(0.7692)).toBe('76.9%')
  })

  it.each(THEMES)('FR605_axe: both forms have no axe violations (%s theme)', async (theme) => {
    setTheme(theme)
    const { container } = render(
      <div>
        <RunUsage usage={workedExampleUsage} />
        <RunUsage usage={mockUsage(1_200, 800, null)} variant="compact" />
      </div>,
    )
    expect(await axeViolations(container)).toEqual([])
  })
})
