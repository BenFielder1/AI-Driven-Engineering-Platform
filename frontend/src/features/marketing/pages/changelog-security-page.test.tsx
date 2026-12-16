import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { DOCS_URL } from '../../../lib/site'
import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { renderRoute } from '../../../test/render'
import { changelog } from '../content/changelog'
import { securityFacts } from '../content/security'

/** The `i`th element, or a failing test. */
function nth(list: readonly HTMLElement[], i: number): HTMLElement {
  const el = list[i]
  if (!el) {
    throw new Error(`no element ${String(i)}`)
  }
  return el
}

afterEach(() => {
  setTheme('light')
})

describe('FR-219 Changelog', () => {
  it('FR219_FR229_FR230_FR245_FR309_FR367_FR392_FR430_FR576_order_and_count: 0.1.0–1.1.0 (semver), newest first, with the PR merge and release dates', () => {
    expect(changelog.map((e) => e.version)).toEqual(['1.1.0', '1.0.0', '0.9.0', '0.8.0', '0.7.0', '0.6.1', '0.6.0', '0.5.0', '0.4.0', '0.3.0', '0.2.0', '0.1.0'])
    // FR-576: 1.1.0 is being built, so its date is null until its release PR. FR-508, FR-430: 1.0.0 is dated by its release PR. FR-392, FR-367, FR-309: 0.9.0, 0.8.0, 0.7.0, 0.6.1 and 0.6.0:
    // their release days (FR-245, FR-230). Then the merge dates of PRs #28, #27, #23, #13 and #1 (gh pr view <n> --json mergedAt).
    expect(changelog.map((e) => e.date)).toEqual([null, '2026-12-15', '2026-12-03', '2026-11-28', '2026-11-23', '2026-11-15', '2026-11-08', '2026-11-04', '2026-11-01', '2026-10-24', '2026-10-22', '2026-10-10'])
    for (const entry of changelog) {
      expect(entry.version, 'FR-229: x.y.z').toMatch(/^\d+\.\d+\.\d+$/)
      expect(entry.highlights.length, entry.version).toBeGreaterThanOrEqual(3)
      expect(entry.highlights.length, entry.version).toBeLessThanOrEqual(6)
      expect(entry.asAide, entry.version).toBe(!['0.6.0', '0.6.1', '0.7.0', '0.8.0', '0.9.0', '1.0.0', '1.1.0'].includes(entry.version))
      // FR-229, D-V6-26: the docs history pages are named by version (history/0.N.0/).
      expect(entry.specHref).toBe(`${DOCS_URL}history/${entry.version}/`)
    }
    // FR-576: the 1.1.0 entry has a Breaking item (two build project routes removed); FR-430: so does 1.0.0 (the Pipeline
    // tab moves); FR-392, FR-371: and 0.9.0.
    expect(changelog[0]?.highlights.some((h) => h.startsWith('Breaking:'))).toBe(true)
    expect(changelog[1]?.highlights.some((h) => h.startsWith('Breaking:'))).toBe(true)
    expect(changelog[2]?.highlights.some((h) => h.startsWith('Breaking:'))).toBe(true)
  })

  it('FR219_page: one entry per version with date, title, "(as AIDE)" for 0.1.0–0.5.0 and a link to its docs page', async () => {
    await renderRoute('/changelog')
    await screen.findByRole('heading', { level: 1, name: 'Changelog' })
    const entries = screen.getAllByTestId('changelog-entry')

    // FR-576: 1.1.0 is listed first as "In preview" (date null). FR-508, FR-430: 1.0.0 follows with its release date, then 0.9.0.
    expect(entries).toHaveLength(12)
    expect(within(nth(entries, 0)).getByText('In preview')).toBeInTheDocument()
    expect(within(nth(entries, 0)).getByRole('heading', { level: 2 })).not.toHaveTextContent('(as AIDE)')
    expect(within(nth(entries, 1)).getByText('15 Dec 2026')).toHaveAttribute('datetime', '2026-12-15')
    expect(screen.queryAllByText('In preview')).toHaveLength(1)
    expect(within(nth(entries, 1)).getByRole('heading', { level: 2 })).not.toHaveTextContent('(as AIDE)')
    expect(within(nth(entries, 2)).getByText('3 Dec 2026')).toHaveAttribute('datetime', '2026-12-03')
    expect(within(nth(entries, 2)).getByRole('heading', { level: 2 })).not.toHaveTextContent('(as AIDE)')
    expect(within(nth(entries, 3)).getByText('28 Nov 2026')).toHaveAttribute('datetime', '2026-11-28')
    expect(within(nth(entries, 3)).getByRole('heading', { level: 2 })).not.toHaveTextContent('(as AIDE)')
    expect(within(nth(entries, 4)).getByText('23 Nov 2026')).toHaveAttribute('datetime', '2026-11-23')
    expect(within(nth(entries, 4)).getByRole('heading', { level: 2 })).not.toHaveTextContent('(as AIDE)')
    expect(within(nth(entries, 5)).getByText('15 Nov 2026')).toHaveAttribute('datetime', '2026-11-15')
    expect(within(nth(entries, 5)).getByRole('heading', { level: 2 })).not.toHaveTextContent('(as AIDE)')
    expect(within(nth(entries, 6)).getByText('8 Nov 2026')).toHaveAttribute('datetime', '2026-11-08')
    expect(within(nth(entries, 6)).getByRole('heading', { level: 2 })).toHaveTextContent(/^Tevrin$/)
    expect(within(nth(entries, 7)).getByRole('heading', { level: 2 })).toHaveTextContent('(as AIDE)')
    expect(within(nth(entries, 7)).getByText('4 Nov 2026')).toHaveAttribute('datetime', '2026-11-04')
    expect(within(nth(entries, 11)).getByRole('link', { name: /^0\.1\.0 spec and notes/ })).toHaveAttribute('href', `${DOCS_URL}history/0.1.0/`)
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
  })

  it.each(THEMES.map((t) => [t]))('FR219_axe: /changelog has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderRoute('/changelog')
    await screen.findByRole('heading', { level: 1 })

    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-217 Security', () => {
  it('FR217_FR547_facts: the spec’s statements, with 1.0.0’s sign-in, apps, scopes, isolation, HTTP tools and consumer secrets, each with a docs link', async () => {
    await renderRoute('/security')
    await screen.findByRole('heading', { level: 1, name: 'Security at Tevrin' })
    const facts = screen.getAllByTestId('security-fact')

    expect(facts.map((f) => f.id)).toEqual([
      'sign-in',
      'client-credentials',
      'scopes',
      'isolation',
      'http-tools',
      'consumer-secrets',
      'secrets',
      'personal-connections',
      'github-tokens',
      'repo-tools',
      'artifacts',
      'audit',
      'headers',
      'no-third-party',
      'tests',
    ])
    for (const fact of facts) {
      const link = within(fact).getByRole('link')
      expect(link.getAttribute('href')).toMatch(new RegExp(`^${DOCS_URL}`))
      expect(link).toHaveAttribute('target', '_blank')
    }
    expect(securityFacts).toHaveLength(facts.length)
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
  })

  it.each(THEMES.map((t) => [t]))('FR217_axe: /security has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderRoute('/security')
    await screen.findByRole('heading', { level: 1 })

    expect(await axeViolations(container)).toEqual([])
  })
})
