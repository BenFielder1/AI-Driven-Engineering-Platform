import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'

import { signInAs } from '../mocks/handlers/auth'
import { seedProject } from '../mocks/handlers/projects'
import { renderRoute } from './render'

/**
 * FR-197: every top-level page names the product Tevrin. The old name ("AIDE") appears nowhere in the rendered DOM text,
 * aria-labels, alt text, titles or `document.title`. Internal identifiers aren't copy (§4.29, FR-201); the pre-0.8.0
 * storage keys, cookies and token prefix are no longer read since 0.9.0 (FR-368).
 */

vi.mock('next/headers', () => ({
  headers: () => Promise.resolve(new Headers({ host: 'localhost:3000' })),
}))

const OLD_NAME = /AIDE/

const ATTRIBUTES = ['aria-label', 'aria-description', 'aria-roledescription', 'alt', 'title', 'placeholder']

/** Every place a person (or assistive technology) reads the product name. */
function visibleCopy(): string[] {
  const copy = [document.title, document.body.textContent]
  for (const element of Array.from(document.body.querySelectorAll('*'))) {
    for (const name of ATTRIBUTES) {
      const value = element.getAttribute(name)
      if (value) {
        copy.push(`${element.tagName.toLowerCase()}[${name}="${value}"]`)
      }
    }
  }
  return copy
}

function expectNoOldName() {
  const offending = visibleCopy().filter((text) => text.includes('AIDE'))
  expect(offending).toEqual([])
}

/** Waits for the page heading, then for the loading placeholders to settle. */
async function settle() {
  await screen.findByRole('heading', { level: 1 })
  await waitFor(() => {
    expect(screen.queryAllByText(/^Loading\b/)).toHaveLength(0)
  })
}

function expectTevrinTitle() {
  expect(document.title).not.toMatch(OLD_NAME)
  if (document.title !== '') {
    expect(document.title).toMatch(/ · Tevrin$/)
  }
}

beforeEach(() => {
  document.title = ''
})

describe('FR-197 no AIDE in the rendered app', () => {
  it.each(['/login', '/register'])('FR197_public_page %s says Tevrin', async (path) => {
    await renderRoute(path)
    await settle()

    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Tevrin')
    expectTevrinTitle()
    expectNoOldName()
  })

  // FR-545: /self-host is gone; FR-543, FR-562: the product pages and /pricing are checked instead.
  it.each([
    '/product',
    '/product/engine',
    '/product/packs',
    '/product/marketplace',
    '/product/developers',
    '/product/build',
    '/how-it-works',
    '/integrations',
    '/security',
    '/pricing',
    '/demo',
  ])('FR197_marketing_page %s has no AIDE', async (path) => {
    await renderRoute(path)
    await settle()

    expectNoOldName()
  })

  /**
   * FR-218 and FR-219 name the old product on purpose: the FAQ's "Was it called AIDE?" and the Changelog's "(as AIDE)"
   * on 0.1.0–0.5.0 (also on Home's Latest changes, FR-212 §7). Only those phrases are allowed; any other "AIDE" fails.
   * `required`: the page must show the first phrase. Home shows the two newest entries, which from 0.6.1 (FR-245) are both
   * Tevrin releases, so "(as AIDE)" is still allowed on `/` but no longer required.
   */
  it.each([
    ['/faq', [/Was it called AIDE\?/g, /shipped as AIDE \(AI-Driven Engineering\)/g], true],
    ['/changelog', [/\(as AIDE\)/g, /shipped under the name AIDE\./g], true],
    ['/', [/\(as AIDE\)/g], false],
  ] as const)('FR197_FR218_FR219_FR245 %s names AIDE only in its history copy', async (path, allowed, required) => {
    await renderRoute(path)
    await settle()

    const offending = visibleCopy()
      .map((text) => allowed.reduce((t, pattern) => t.replace(pattern, ''), text))
      .filter((text) => text.includes('AIDE'))
    expect(offending).toEqual([])
    if (required) {
      expect(document.body.textContent).toMatch(allowed[0])
    }
  })

  it.each([
    '/build',
    '/build/new',
    '/account',
    '/account/connections',
    '/connections',
    '/notifications',
    '/admin',
    '/admin/users',
    '/admin/runs',
    '/admin/events',
    '/admin/dead-letters',
    '/admin/integrations',
    '/approvals/unknown-token',
  ])('FR197_app_page %s has no AIDE', async (path) => {
    signInAs({ systemRole: 'admin' })
    await renderRoute(path)
    await settle()

    expectTevrinTitle()
    expectNoOldName()
  })

  it.each([
    '',
    '/activity',
    '/analysis',
    '/artifacts',
    '/refinement',
    '/specification',
    '/planning',
    '/execution',
    '/review',
    '/release',
    '/deployments',
    '/migrations',
    '/runs',
    '/settings',
    '/settings/git',
  ])('FR197_project_page /build/:id%s has no AIDE', async (suffix) => {
    signInAs({ systemRole: 'admin' })
    const project = seedProject()
    await renderRoute(`/build/${project.id}${suffix}`)
    await settle()

    expectTevrinTitle()
    expectNoOldName()
  })

  it('FR197_shell: the sidebar lockup, footer and navigation drawer say Tevrin', async () => {
    signInAs()
    await renderRoute('/build')
    await settle()

    expect(screen.getByRole('link', { name: 'Tevrin home' })).toBeInTheDocument()
    expect(screen.getByRole('contentinfo')).toHaveTextContent('Tevrin')

    await userEvent.setup().click(screen.getByRole('button', { name: 'Open navigation' }))
    const drawer = await screen.findByRole('dialog')
    expect(within(drawer).getByText('Pages in Tevrin')).toBeInTheDocument()
    expectNoOldName()
  })

  it('FR197_metadata: the root title is Tevrin', async () => {
    const { generateMetadata } = await import('../app/layout')
    const metadata = await generateMetadata()

    expect(metadata.title).toBe('Tevrin')
    expect(JSON.stringify(metadata)).not.toMatch(OLD_NAME)
  })
})
