import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it } from 'vitest'
import { z } from 'zod'

import { renderWithProviders } from '../test/render'
import {
  buildHref,
  interpolatePath,
  isActiveHref,
  Link,
  matchPath,
  Navigate,
  parseSearch,
  stringifySearch,
  useLocation,
  useNavigate,
  useSearch,
  useSetSearch,
} from './navigation'

const at = (pathname: string, search: Record<string, string> = {}) => ({ pathname, search })

describe('FR-94 navigation adapter: pure helpers', () => {
  it('FR-94: stringifies search like TanStack (undefined dropped, %20 for spaces, order kept)', () => {
    expect(stringifySearch({ search: 'bob @', page: 2, flag: true, none: undefined, nil: null })).toBe('?search=bob%20%40&page=2&flag=true')
    expect(stringifySearch({})).toBe('')
    expect(parseSearch('?a=1&b=x%20y')).toEqual({ a: '1', b: 'x y' })
  })

  it('FR-94: interpolates $param and [param] patterns and rejects missing params', () => {
    expect(interpolatePath('/build/$projectId/settings/$section', { projectId: 'p 1', section: 'git' })).toBe('/build/p%201/settings/git')
    expect(interpolatePath('/build/[projectId]', { projectId: 'abc' })).toBe('/build/abc')
    expect(() => interpolatePath('/build/$projectId')).toThrow(/projectId/)
  })

  it('FR-94: builds hrefs from to/params/search/hash, the current path, updaters and `search: true`', () => {
    const here = at('/admin/runs', { status: 'failed', page: '2' })
    expect(buildHref({ to: '/build/$projectId/runs', params: { projectId: 'a' }, search: { run: 'r1' } }, here)).toBe('/build/a/runs?run=r1')
    expect(buildHref({ search: { status: 'ok' } }, here)).toBe('/admin/runs?status=ok')
    expect(buildHref({ to: '.', search: (prev) => ({ ...prev, page: undefined }) }, here)).toBe('/admin/runs?status=failed')
    expect(buildHref({ search: true }, here)).toBe('/admin/runs?status=failed&page=2')
    expect(buildHref({ to: '/build/$projectId', params: { projectId: 'a' }, hash: 'pending-gate-1' }, here)).toBe('/build/a#pending-gate-1')
    expect(buildHref({ href: '/login?returnUrl=%2Faccount' }, here)).toBe('/login?returnUrl=%2Faccount')
  })

  it('FR-62: ?release= is kept across project pages unless the link sets it (retainSearchParams parity)', () => {
    const here = at('/build/a/review', { release: '1.1.0', cycle: '2' })
    expect(buildHref({ to: '/build/$projectId/runs', params: { projectId: 'a' } }, here)).toBe('/build/a/runs?release=1.1.0')
    expect(buildHref({ to: '/build/$projectId', params: { projectId: 'b' }, search: { release: undefined } }, here)).toBe('/build/b')
    expect(buildHref({ href: '/build/a/execution' }, here)).toBe('/build/a/execution?release=1.1.0')
    expect(buildHref({ to: '/build' }, here)).toBe('/build')
    expect(buildHref({ to: '/build/new' }, here)).toBe('/build/new')
  })

  it('FR-94: matches paths exactly or fuzzily, with decoded params', () => {
    expect(matchPath('/build/$projectId', '/build/a%20b')).toEqual({ projectId: 'a b' })
    expect(matchPath('/build/$projectId', '/build/a/runs')).toBeNull()
    expect(matchPath('/build/$projectId', '/build/a/runs', { fuzzy: true })).toEqual({ projectId: 'a' })
  })

  it('FR-94: active links follow TanStack (prefix by default, exact on request, search as a subset)', () => {
    expect(isActiveHref(at('/build/a/runs'), '/build')).toBe(true)
    expect(isActiveHref(at('/build/a/runs'), '/build', { exact: true })).toBe(false)
    expect(isActiveHref(at('/buildx'), '/build')).toBe(false)
    expect(isActiveHref(at('/notifications', { unread: 'true' }), '/notifications?unread=true')).toBe(true)
    expect(isActiveHref(at('/notifications'), '/notifications?unread=true')).toBe(false)
    expect(isActiveHref(at('/notifications'), '/notifications?unread=true', { includeSearch: false })).toBe(true)
  })

  it('FR-94: includeHash makes a link active only when the hash matches too (TanStack semantics)', () => {
    const withHash = (hash: string) => ({ ...at('/build/a'), hash })
    expect(isActiveHref(withHash(''), '/build/a#stage-gates', { exact: true })).toBe(true)
    expect(isActiveHref(withHash(''), '/build/a#stage-gates', { exact: true, includeHash: true })).toBe(false)
    expect(isActiveHref(withHash('#stage-gates'), '/build/a#stage-gates', { exact: true, includeHash: true })).toBe(true)
    expect(isActiveHref(withHash('stage-gates'), '/build/a#stage-gates', { includeHash: true })).toBe(true)
    expect(isActiveHref(withHash('#other'), '/build/a#stage-gates', { includeHash: true })).toBe(false)
    expect(isActiveHref(withHash('#other'), '/build/a', { includeHash: true })).toBe(false)
    expect(isActiveHref(withHash(''), '/build/a', { includeHash: true })).toBe(true)
  })

  it('FR-94: a Link with includeHash becomes active once the URL carries its hash', async () => {
    const { router } = renderWithProviders(
      <Link to="/build/$projectId" params={{ projectId: 'a' }} hash="stage-gates" activeOptions={{ exact: true, includeHash: true }}>
        Review the gate
      </Link>,
      { url: '/build/a' },
    )
    const link = screen.getByRole('link', { name: 'Review the gate' })
    expect(link).toHaveAttribute('href', '/build/a#stage-gates')
    expect(link).not.toHaveAttribute('aria-current')

    await userEvent.setup().click(link)

    expect(router.state.location.hash).toBe('#stage-gates')
    await waitFor(() => {
      expect(screen.getByRole('link', { name: 'Review the gate' })).toHaveAttribute('aria-current', 'page')
    })
  })
})

function Probe() {
  const location = useLocation()
  return <output data-testid="href">{location.href}</output>
}

describe('FR-94 navigation adapter: components and hooks', () => {
  it('FR-94: Link renders the href, marks the active link and navigates on click', async () => {
    const { router } = renderWithProviders(
      <>
        <Link to="/admin" activeOptions={{ exact: true }} activeProps={{ className: 'on' }} inactiveProps={{ className: 'off' }} className="base">
          Overview
        </Link>
        <Link to="/admin/users" activeProps={{ className: 'on' }} inactiveProps={{ className: 'off' }} className="base">
          Users
        </Link>
        <Probe />
      </>,
      { url: '/admin' },
    )
    const overview = screen.getByRole('link', { name: 'Overview' })
    expect(overview).toHaveAttribute('aria-current', 'page')
    expect(overview).toHaveAttribute('data-status', 'active')
    expect(overview).toHaveClass('base', 'on')
    const users = screen.getByRole('link', { name: 'Users' })
    expect(users).toHaveAttribute('href', '/admin/users')
    expect(users).toHaveClass('base', 'off')

    await userEvent.click(users)

    expect(router.href).toBe('/admin/users')
    expect(screen.getByRole('link', { name: 'Users' })).toHaveAttribute('aria-current', 'page')
    expect(screen.getByRole('link', { name: 'Overview' })).not.toHaveAttribute('aria-current')
  })

  it('FR584_link_current_exact: a prefix-active link is styled active but is aria-current="page" only on its exact page, unless it opts in', () => {
    renderWithProviders(
      <>
        <Link to="/build/$projectId" params={{ projectId: 'a' }} activeProps={{ className: 'on' }}>
          Project
        </Link>
        <Link to="/build/$projectId" params={{ projectId: 'a' }} hash="pending-gate-g1">
          Escalation gate
        </Link>
        <Link to="/build/$projectId" params={{ projectId: 'a' }} currentOnPrefix>
          Section
        </Link>
        <Link to="/build/$projectId/execution" params={{ projectId: 'a' }}>
          Execution
        </Link>
      </>,
      { url: '/build/a/execution' },
    )
    const project = screen.getByRole('link', { name: 'Project' })
    expect(project).toHaveAttribute('data-status', 'active')
    expect(project).toHaveClass('on')
    expect(project).not.toHaveAttribute('aria-current')
    expect(screen.getByRole('link', { name: 'Escalation gate' })).not.toHaveAttribute('aria-current')
    expect(screen.getByRole('link', { name: 'Section' })).toHaveAttribute('aria-current', 'page')
    expect(screen.getByRole('link', { name: 'Execution' })).toHaveAttribute('aria-current', 'page')
  })

  it('FR584_link_current_hash: a link with a hash is the current page only when the URL carries that hash', () => {
    renderWithProviders(
      <Link to="/build/$projectId" params={{ projectId: 'a' }} hash="pending-gate-g1">
        Escalation gate
      </Link>,
      { url: '/build/a' },
    )
    expect(screen.getByRole('link', { name: 'Escalation gate' })).not.toHaveAttribute('aria-current')
  })

  it('FR-94: an explicit aria-current wins over the automatic one', () => {
    renderWithProviders(
      <Link to="/build" aria-current={undefined}>
        Projects
      </Link>,
      { url: '/build' },
    )
    expect(screen.getByRole('link', { name: 'Projects' })).not.toHaveAttribute('aria-current')
  })

  it('FR-95: useSearch parses with a validator function or a Zod schema; useSetSearch writes the URL', async () => {
    const schema = z.object({ page: z.coerce.number().int().min(2).optional().catch(undefined) })
    function Page() {
      const fn = useSearch((raw) => ({ q: typeof raw.q === 'string' ? raw.q : undefined }))
      const zod = useSearch(schema)
      const setSearch = useSetSearch()
      return (
        <>
          <p>q={fn.q ?? '-'}</p>
          <p>page={zod.page ?? '-'}</p>
          <button type="button" onClick={() => void setSearch({ q: 'next', page: 3 }, { replace: true })}>
            Next
          </button>
        </>
      )
    }
    const { router } = renderWithProviders(<Page />, { url: '/admin/users?q=bob&page=x' })
    expect(screen.getByText('q=bob')).toBeInTheDocument()
    expect(screen.getByText('page=-')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Next' }))

    expect(router.href).toBe('/admin/users?q=next&page=3')
    expect(router.calls.at(-1)?.type).toBe('replace')
    expect(screen.getByText('page=3')).toBeInTheDocument()
  })

  it('FR-94: useNavigate resolves once the new location has rendered', async () => {
    function Nav() {
      const navigate = useNavigate()
      const [settled, setSettled] = useState(false)
      return (
        <>
          <button
            type="button"
            onClick={() => {
              void navigate({ to: '/build/$projectId', params: { projectId: 'p1' } }).then(() => {
                setSettled(true)
              })
            }}
          >
            Go
          </button>
          {settled && <p>settled</p>}
          <Probe />
        </>
      )
    }
    const { router } = renderWithProviders(<Nav />, { url: '/build' })
    await userEvent.click(screen.getByRole('button', { name: 'Go' }))
    expect(await screen.findByText('settled')).toBeInTheDocument()
    expect(router.href).toBe('/build/p1')
    expect(screen.getByTestId('href')).toHaveTextContent('/build/p1')
  })

  it('FR-94: <Navigate replace> redirects on mount', async () => {
    const { router } = renderWithProviders(<Navigate to="/build/$projectId/settings/$section" params={{ projectId: 'p', section: 'general' }} replace />, {
      url: '/build/p/settings',
    })
    await waitFor(() => {
      expect(router.href).toBe('/build/p/settings/general')
    })
    expect(router.calls.at(-1)?.type).toBe('replace')
  })
})
