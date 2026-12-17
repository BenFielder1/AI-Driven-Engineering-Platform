import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'

import { messageFor } from '../../lib/errors'
import { authDb, signInAs } from '../../mocks/handlers/auth'
import { configureBitbucketConsumer } from '../../mocks/handlers/bitbucket'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { fullPageNavigations } from '../../test/full-page'
import { currentHref, renderRoute } from '../../test/render'
import { signInStartHref } from './auth-redirects'

afterEach(() => {
  setTheme('light')
})

describe('FR-538 /login is a redirect page', () => {
  it.each([
    // §4.123 examples: a local path comes back as it is; another origin lands on /home.
    ['/build/42?tab=gates', '/api/auth/signin?returnUrl=%2Fbuild%2F42%3Ftab%3Dgates'],
    ['//evil.example/x', '/api/auth/signin?returnUrl=%2Fhome'],
    ['/\\evil.example', '/api/auth/signin?returnUrl=%2Fhome'],
    ['https://evil.example', '/api/auth/signin?returnUrl=%2Fhome'],
    ['/login', '/api/auth/signin?returnUrl=%2Fhome'],
    ['/register?x=1', '/api/auth/signin?returnUrl=%2Fhome'],
    ['/api/auth/logout', '/api/auth/signin?returnUrl=%2Fhome'],
    [undefined, '/api/auth/signin?returnUrl=%2Fhome'],
    // FR-528: a pre-1.0.0 return URL goes to /build directly.
    ['/projects/p1', '/api/auth/signin?returnUrl=%2Fbuild%2Fp1'],
  ])('FR538_return_url: returnUrl %s → %s', (returnUrl, href) => {
    expect(signInStartHref(returnUrl)).toBe(href)
  })

  it('FR538_login_redirects: /login?returnUrl=X goes (full page) to /api/auth/signin?returnUrl=X, saying so meanwhile', async () => {
    await renderRoute('/login?returnUrl=%2Fbuild%2F42%3Ftab%3Dgates')

    expect((await screen.findByText('Signing you in…')).closest('[role="status"]')).not.toBeNull()
    expect(screen.getByRole('heading', { level: 1, name: 'Sign in to Tevrin' })).toBeInTheDocument()
    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Fbuild%2F42%3Ftab%3Dgates'])
    })
    expect(screen.getByRole('link', { name: 'Continue' })).toHaveAttribute(
      'href',
      '/api/auth/signin?returnUrl=%2Fbuild%2F42%3Ftab%3Dgates',
    )
  })

  it('FR538_login_open_redirect: /login?returnUrl=//evil.example/x starts the sign-in for /home', async () => {
    await renderRoute('/login?returnUrl=%2F%2Fevil.example%2Fx')

    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Fhome'])
    })
  })

  it('FR538_sign_in_failed: ?error=SIGN_IN_FAILED shows the message and Try again, and does not redirect', async () => {
    const { router } = await renderRoute('/login?error=SIGN_IN_FAILED&returnUrl=%2Faccount')

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent(messageFor('SIGN_IN_FAILED'))
    expect(alert).toHaveTextContent("We couldn't sign you in. Try again.")
    expect(fullPageNavigations()).toEqual([])
    expect(currentHref(router)).toBe('/login?error=SIGN_IN_FAILED&returnUrl=%2Faccount')

    await userEvent.setup().click(screen.getByRole('button', { name: 'Try again' }))

    expect((await screen.findByText('Signing you in…')).closest('[role="status"]')).not.toBeNull()
    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Faccount'])
    })
  })

  it('FR538_git_host_failure: a Git-host sign-in failure shows its reason and Try again', async () => {
    await renderRoute('/login?error=GITHUB_AUTH_FAILED&reason=already_linked')

    expect(await screen.findByRole('alert')).toHaveTextContent('This GitHub account is already linked to another Tevrin user.')
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument()
    expect(fullPageNavigations()).toEqual([])
  })

  it('FR538_unknown_error: an unknown error value reads as SIGN_IN_FAILED', async () => {
    await renderRoute('/login?error=SOMETHING_ELSE')

    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't sign you in. Try again.")
    expect(fullPageNavigations()).toEqual([])
  })

  it.each(THEMES.map((t) => [t]))('FR538_login_error_axe: /login?error=SIGN_IN_FAILED has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderRoute('/login?error=SIGN_IN_FAILED')
    await screen.findByRole('button', { name: 'Try again' })

    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-538 /register is a redirect page', () => {
  it('FR538_register_prompt_create: /register?returnUrl=X goes to /api/auth/signin?returnUrl=X&prompt=create', async () => {
    await renderRoute('/register?returnUrl=%2Fbuild%2Fnew')

    expect(await screen.findByRole('heading', { level: 1, name: 'Create your Tevrin account' })).toBeInTheDocument()
    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Fbuild%2Fnew&prompt=create'])
    })
  })

  it('FR538_register_default: /register goes to the sign-in start for /home with prompt=create', async () => {
    await renderRoute('/register')

    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Fhome&prompt=create'])
    })
  })

  it.each(THEMES.map((t) => [t]))('FR538_register_axe: /register has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderRoute('/register')
    await screen.findByText('Taking you to create your account…')

    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-538 Git-host linking while signed in is unchanged', () => {
  it('FR538_linking_unchanged: Settings → Security → Link GitHub and Connections → Connect with Bitbucket still start in the API', async () => {
    authDb.githubMode = 'oauth'
    signInAs({ githubLinked: false })
    configureBitbucketConsumer()
    const { unmount } = await renderRoute('/settings/security')
    expect(await screen.findByRole('link', { name: 'Link GitHub' })).toHaveAttribute('href', '/api/auth/github/link?returnUrl=%2Fsettings%2Fsecurity')
    unmount()

    await renderRoute('/settings/connections')
    const section = await screen.findByRole('region', { name: 'Bitbucket' })
    const connect = await within(section).findByRole('link', { name: 'Connect with Bitbucket' })
    expect(connect).toHaveAttribute('href', '/api/auth/bitbucket/start?mode=connect&returnUrl=%2Fsettings%2Fconnections%3Fbitbucket%3Dconnected')
    expect(fullPageNavigations()).toEqual([])
  })
})

describe('FR-210 / FR-208: one h1 on the auth pages', () => {
  it.each([['/login'], ['/register'], ['/login?error=SIGN_IN_FAILED']])('FR210_single_h1: %s renders exactly one h1', async (path) => {
    await renderRoute(path)
    await screen.findByRole('heading', { level: 1 })

    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
  })
})

describe('FR-583: the auth card is a flat surface (§7.2)', () => {
  it('FR583_auth_card_flat: /login has no glow and its card has a hairline border and no shadow', async () => {
    const { container } = await renderRoute('/login?error=SIGN_IN_FAILED')
    const heading = await screen.findByRole('heading', { level: 1 })

    const card = heading.closest('.rounded-xl')
    expect(card).not.toBeNull()
    expect(card).toHaveClass('border', 'border-border')
    expect(card?.className).not.toMatch(/shadow-/)
    expect(container.querySelector('[data-testid="auth-glow"]')).toBeNull()
    expect(container.innerHTML).not.toMatch(/blur-|bg-signal|gradient/)
  })
})
