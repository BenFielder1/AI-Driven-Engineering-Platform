// FR-197: copy that names the product says Tevrin (it said AIDE before 0.6.0); the assertions below use the new copy.
import { screen, waitFor } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { fullPageNavigations } from '../../test/full-page'
import { currentHref, renderRoute } from '../../test/render'

describe('Route guards (FR-1)', () => {
  it('FR-1: a signed-out visitor to /account is sent to /login with a returnUrl', async () => {
    const { router } = await renderRoute('/account')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in to Tevrin' })).toBeInTheDocument()
    expect(currentHref(router)).toBe('/login?returnUrl=%2Faccount')
  })

  it('FR-211: a signed-out visitor to / gets the marketing Home, not the sign-in page (it redirected before 0.6.0)', async () => {
    const { router } = await renderRoute('/')

    // FR-546: the h1 is the §7.1 headline (it was the 0.6.0 tagline).
    expect(await screen.findByRole('heading', { level: 1, name: /^AI workflows you can watch, approve and ship\./ })).toBeInTheDocument()
    expect(currentHref(router)).toBe('/')
  })

  it('FR-207 / FR-211: a signed-in user visiting / lands on Home (/home; it was /projects before 0.6.0)', async () => {
    signInAs({ name: 'Ada' })
    const { router } = await renderRoute('/')

    expect(await screen.findByRole('heading', { level: 1, name: 'Welcome, Ada' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/home')
  })

  it('FR-1 / FR-207: a signed-in user visiting /login goes to Home (/home; it was /projects before 0.6.0)', async () => {
    signInAs({ name: 'Ada' })
    const { router } = await renderRoute('/login')

    expect(await screen.findByRole('heading', { level: 1, name: 'Welcome, Ada' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/home')
  })

  it('FR-1 / FR-207: a signed-in user visiting /register goes to /home', async () => {
    signInAs()
    const { router } = await renderRoute('/register')

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/home')
    })
  })

  it('FR-2, FR-586: a GitHub link failure while signed in is shown on Settings → Security', async () => {
    signInAs()
    const { router } = await renderRoute('/login?error=GITHUB_AUTH_FAILED&reason=already_linked')

    expect(
      await screen.findByText('This GitHub account is already linked to another Tevrin user.'),
    ).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/settings/security')
  })

  it('FR-97, FR538_deep_link: a signed-out deep link keeps path and search in returnUrl and starts the sign-in for it', async () => {
    const { router } = await renderRoute('/build/abc/review?cycle=2')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in to Tevrin' })).toBeInTheDocument()
    expect(currentHref(router)).toBe('/login?returnUrl=%2Fbuild%2Fabc%2Freview%3Fcycle%3D2')
    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Fbuild%2Fabc%2Freview%3Fcycle%3D2'])
    })
  })

  it('FR538_no_loop: a signed-out /login?error=SIGN_IN_FAILED stays on the page (no redirect)', async () => {
    const { router } = await renderRoute('/login?error=SIGN_IN_FAILED&returnUrl=%2Faccount')

    expect(await screen.findByRole('button', { name: 'Try again' })).toBeInTheDocument()
    expect(currentHref(router)).toBe('/login?error=SIGN_IN_FAILED&returnUrl=%2Faccount')
    expect(fullPageNavigations()).toEqual([])
  })

  it('FR538_signed_in_error: a signed-in user on /login?error=SIGN_IN_FAILED goes on to the returnUrl', async () => {
    signInAs({ name: 'Ada' })
    const { router } = await renderRoute('/login?error=SIGN_IN_FAILED&returnUrl=%2Faccount')

    await waitFor(() => {
      // FR-586: /account redirects to Settings → Profile.
      expect(router.state.location.pathname).toBe('/settings/profile')
    })
    expect(fullPageNavigations()).toEqual([])
  })

  it('shows a not-found page for unknown routes', async () => {
    await renderRoute('/does-not-exist')

    expect(await screen.findByRole('heading', { level: 1, name: 'Page not found' })).toBeInTheDocument()
  })
})
