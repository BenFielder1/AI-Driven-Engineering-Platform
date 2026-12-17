// FR-197: copy that names the product says Tevrin (it said AIDE before 0.6.0); the assertions below use the new copy.
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { authDb, signInAs } from '../../mocks/handlers/auth'
import { GITLAB_COM_ID, gitlabDb } from '../../mocks/handlers/gitlab'
import { fullPageNavigations } from '../../test/full-page'
import { currentHref, renderRoute } from '../../test/render'

function pendingLink() {
  gitlabDb.pendingLink = {
    instanceId: GITLAB_COM_ID,
    instanceName: 'GitLab.com',
    login: 'ada-gl',
    email: 'ada@example.com',
    expiresAt: '2099-01-01T00:00:00Z',
  }
}

describe('Sign in with GitLab (FR-131)', () => {
  it('FR131_git_auth_failed: ?error=GIT_AUTH_FAILED&provider=gitlab shows the reason', async () => {
    await renderRoute('/login?error=GIT_AUTH_FAILED&reason=email_required&provider=gitlab')
    const text = await screen.findByText(/GitLab didn't share a verified email address/)
    expect(text.closest('[role="alert"]')).toHaveTextContent("Sign-in didn't complete")
  })

  it('FR131_git_auth_failed_busy: reason=busy asks to try again in a minute', async () => {
    await renderRoute('/login?error=GIT_AUTH_FAILED&reason=busy&provider=gitlab')
    expect(await screen.findByText('Too many sign-ins are in progress. Try again in a minute.')).toBeInTheDocument()
  })

  it('FR131_link_signed_in_stays: a signed-in user on ?link=gitlab sees the confirmation, not a redirect', async () => {
    signInAs({ email: 'ada@example.com' })
    pendingLink()
    const { router } = await renderRoute('/login?link=gitlab')

    const panel = await screen.findByRole('region', { name: 'Link your GitLab account' })
    expect(panel).toHaveTextContent("You're signed in as ada@example.com")
    expect(screen.queryByRole('button', { name: 'Sign in' })).not.toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/login')
  })

  it('FR131_link_wrong_account: FORBIDDEN explains to sign in to the matching account', async () => {
    signInAs({ email: 'other@example.com' })
    pendingLink()
    await renderRoute('/login?link=gitlab')
    const user = userEvent.setup()

    const panel = await screen.findByRole('region', { name: 'Link your GitLab account' })
    await user.click(within(panel).getByRole('button', { name: 'Link GitLab account' }))

    expect(await within(panel).findByText(/You're signed in to a different Tevrin account/)).toBeInTheDocument()
    expect(gitlabDb.linkConfirmed).toBe(false)
  })

  it('FR131_link_cancel: cancelling discards the pending link', async () => {
    pendingLink()
    await renderRoute('/login?link=gitlab')
    const user = userEvent.setup()

    const panel = await screen.findByRole('region', { name: 'Link your GitLab account' })
    await user.click(within(panel).getByRole('button', { name: 'Cancel linking' }))

    await waitFor(() => {
      expect(screen.queryByRole('region', { name: 'Link your GitLab account' })).not.toBeInTheDocument()
    })
    expect(gitlabDb.pendingLink).toBeNull()
    expect(authDb.currentUserId).toBeNull()
    // FR-538: signed out, the page then goes on to the sign-in start.
    await waitFor(() => {
      expect(fullPageNavigations()).toEqual(['/api/auth/signin?returnUrl=%2Fhome'])
    })
  })

  it('FR538_link_signed_out: signed out, the panel offers Cancel only and points to the sign-in page (no form here)', async () => {
    pendingLink()
    await renderRoute('/login?link=gitlab')

    const panel = await screen.findByRole('region', { name: 'Link your GitLab account' })
    expect(panel).toHaveTextContent('continue with GitLab on the sign-in page')
    expect(within(panel).queryByRole('button', { name: 'Link GitLab account' })).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Password')).not.toBeInTheDocument()
    expect(fullPageNavigations()).toEqual([])
  })

  it('FR131_link_expired: no pending link says so', async () => {
    await renderRoute('/login?link=gitlab')
    expect(await screen.findByText(/no longer waiting to be linked/)).toBeInTheDocument()
  })

  it('FR131_link_stale_signed_in: a signed-in user with no pending link can continue to the destination', async () => {
    signInAs({ email: 'ada@example.com' })
    const { router } = await renderRoute('/login?link=gitlab&returnUrl=%2Faccount')
    const user = userEvent.setup()

    expect(await screen.findByText(/no longer waiting to be linked/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Continue' }))

    await waitFor(() => {
      // FR-586: /account now redirects to Settings → Profile.
      expect(currentHref(router)).toBe('/settings/profile')
    })
  })
})
