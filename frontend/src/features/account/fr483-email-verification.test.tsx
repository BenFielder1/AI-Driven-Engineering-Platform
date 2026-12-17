import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'

import { authDb, seedUser, signInAs, VERIFICATION_LINKS_PER_DAY } from '../../mocks/handlers/auth'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { tokenFromHash } from './verify-email-page'

const emailSection = () => within(screen.getByRole('region', { name: /^Email/ }))

async function openAccount() {
  const utils = await renderRoute('/settings/profile')
  await screen.findByRole('heading', { level: 1, name: 'Profile' })
  await screen.findByRole('heading', { level: 2, name: 'Email' })
  return { ...utils, user: userEvent.setup() }
}

describe('FR-483: Settings → Profile’s email state', () => {
  it('FR483_verified: a verified email shows Verified and no action', async () => {
    signInAs({ emailVerified: true })
    await openAccount()
    expect(emailSection().getByText('Verified')).toBeInTheDocument()
    expect(emailSection().queryByRole('button', { name: 'Send verification link' })).not.toBeInTheDocument()
  })

  it('FR483_send_link: with SMTP on, an unverified account sends a link (202) and is told where it went', async () => {
    authDb.emailVerification = true
    signInAs({ email: 'ana@acme.test', emailVerified: false })
    const { user, container } = await openAccount()
    expect(emailSection().getByText('Not verified')).toBeInTheDocument()
    await user.click(await emailSection().findByRole('button', { name: 'Send verification link' }))
    expect(await screen.findByText("We've sent a link to ana@acme.test. Open it to verify your email.")).toBeInTheDocument()
    expect(authDb.verificationRequests.size).toBe(1)
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR483_rate_limited: past the daily cap (429) the copy says so', async () => {
    authDb.emailVerification = true
    const me = signInAs({ emailVerified: false })
    authDb.verificationRequests.set(me.id, VERIFICATION_LINKS_PER_DAY)
    const { user } = await openAccount()
    await user.click(await emailSection().findByRole('button', { name: 'Send verification link' }))
    expect(await screen.findByText(/You've asked for several links recently./)).toBeInTheDocument()
  })

  it('FR483_already_verified: a 409 (verified elsewhere meanwhile) refreshes the state', async () => {
    authDb.emailVerification = true
    const me = signInAs({ emailVerified: false })
    const { user } = await openAccount()
    const send = await emailSection().findByRole('button', { name: 'Send verification link' })
    const stored = authDb.users.find((u) => u.id === me.id)
    if (stored) stored.emailVerified = true
    await user.click(send)
    expect(await screen.findByText(/Your email is already verified, or this server can't send email/)).toBeInTheDocument()
    expect(await emailSection().findByText('Verified')).toBeInTheDocument()
  })

  it('FR483_no_smtp: without SMTP there is no send button, and a note gives the other ways', async () => {
    signInAs({ emailVerified: false })
    await openAccount()
    expect(await screen.findByTestId('smtp-not-configured')).toHaveTextContent('ask an admin to mark it verified')
    expect(emailSection().queryByRole('button', { name: 'Send verification link' })).not.toBeInTheDocument()
  })
})

describe('FR-483, D-1.0.0-61: /verify-email', () => {
  const seen: { url: string; body: string }[] = []
  const record = async ({ request }: { request: Request }) => {
    seen.push({ url: request.url, body: request.method === 'GET' ? '' : await request.clone().text() })
  }
  afterEach(() => {
    server.events.removeAllListeners()
    seen.length = 0
  })

  function seedLink(state: 'valid' | 'used' | 'expired' = 'valid') {
    const owner = seedUser({ email: 'raj@acme.test', emailVerified: false })
    const token = 'tok_Zm9vYmFyYmF6cXV4MTIzNDU2'
    authDb.verificationTokens.set(token, { userId: owner.id, state })
    return { owner, token }
  }

  it('FR483_confirm: the token goes only into the confirm POST body, the hash is cleared, and the email is verified', async () => {
    server.events.on('request:start', record)
    const { owner, token } = seedLink()
    const { container } = await renderRoute(`/verify-email#token=${token}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Your email is verified' })).toBeInTheDocument()
    expect(window.location.hash).toBe('')
    expect(window.location.href).not.toContain(token)
    const carrying = seen.filter((r) => r.url.includes(token) || r.body.includes(token))
    expect(carrying).toHaveLength(1)
    expect(carrying[0]?.url).toMatch(/\/api\/auth\/verify-email\/confirm$/)
    expect(JSON.parse(carrying[0]?.body ?? '{}')).toEqual({ token })
    expect(seen.every((r) => !r.url.includes(token))).toBe(true)
    for (const storage of [localStorage, sessionStorage]) {
      const values = Array.from({ length: storage.length }, (_, i) => `${storage.key(i) ?? ''}=${storage.getItem(storage.key(i) ?? '') ?? ''}`)
      expect(values.join(' ')).not.toContain(token)
    }
    expect(document.body.innerHTML).not.toContain(token)
    expect(authDb.users.find((u) => u.id === owner.id)?.emailVerified).toBe(true)
    expect(screen.getByRole('link', { name: 'Go to your account' })).toHaveAttribute('href', '/settings/profile')
    expect(document.title).toBe('Your email is verified · Tevrin')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR483_signed_in: a signed-in user isn’t sent away, so the token isn’t lost', async () => {
    signInAs({ emailVerified: false })
    const { token } = seedLink()
    const { router } = await renderRoute(`/verify-email#token=${token}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Your email is verified' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/verify-email')
  })

  it.each([
    ['used', 'This link has already been used', 'This verification link has already been used.'],
    ['expired', 'This link has expired', 'This verification link has expired. Ask for a new one in Settings → Profile.'],
  ] as const)('FR483_link_%s: 410 shows its own copy and no retry', async (state, title, copy) => {
    const { token } = seedLink(state)
    await renderRoute(`/verify-email#token=${token}`)
    expect(await screen.findByRole('heading', { level: 1, name: title })).toBeInTheDocument()
    expect(screen.getByText(new RegExp(copy.replace(/[.]/g, '\\.')))).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Try again' })).not.toBeInTheDocument()
    expect(window.location.hash).toBe('')
  })

  it('FR483_link_unknown: an unknown token (404) says the link isn’t valid', async () => {
    await renderRoute('/verify-email#token=not-a-real-token')
    expect(await screen.findByRole('heading', { level: 1, name: 'This link isn’t valid' })).toBeInTheDocument()
    expect(screen.getByText(/This verification link isn't valid/)).toBeInTheDocument()
  })

  it('FR483_link_missing: no token sends nothing and says the link is incomplete', async () => {
    server.events.on('request:start', record)
    await renderRoute('/verify-email')
    expect(await screen.findByRole('heading', { level: 1, name: 'This link is incomplete' })).toBeInTheDocument()
    await waitFor(() => {
      expect(seen.some((r) => r.url.includes('/verify-email/confirm'))).toBe(false)
    })
  })

  it('FR483_token_from_hash: reads only the fragment’s token', () => {
    expect(tokenFromHash('#token=abc')).toBe('abc')
    expect(tokenFromHash('#other=1&token=x%2By')).toBe('x+y')
    expect(tokenFromHash('')).toBeNull()
    expect(tokenFromHash('#token=')).toBeNull()
  })
})

describe('FR-483, FR-484: admin actions', () => {
  it('FR483_admin_mark_verified: an admin marks a user’s email verified on the Users page', async () => {
    signInAs({ systemRole: 'admin', emailVerified: true })
    seedUser({ name: 'Raj', email: 'raj@acme.test', emailVerified: false })
    await renderRoute('/admin/users')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Mark raj@acme.test verified' }))
    expect(await screen.findByText('raj@acme.test is now verified.')).toBeInTheDocument()
    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Mark raj@acme.test verified' })).not.toBeInTheDocument()
    })
    // The button is gone: focus is on its cell, which now says Verified.
    await waitFor(() => {
      expect(document.activeElement).toHaveTextContent('Verified')
    })
    expect(document.activeElement).not.toBe(document.body)
    expect(authDb.users.find((u) => u.email === 'raj@acme.test')?.emailVerified).toBe(true)
  })

  it('FR484_admin_unlist: an admin unlists an official pack and lists it again', async () => {
    signInAs({ systemRole: 'admin' })
    await renderRoute('/admin/integrations')
    const user = userEvent.setup()
    const packs = await screen.findByRole('list', { name: 'Official packs' })
    await user.click(within(packs).getByRole('button', { name: 'Unlist Market research desk' }))
    expect(await within(packs).findByRole('button', { name: 'List Market research desk' })).toBeInTheDocument()
    expect(within(packs).getByText('Unlisted')).toBeInTheDocument()
    await user.click(within(packs).getByRole('button', { name: 'List Market research desk' }))
    expect(await within(packs).findByRole('button', { name: 'Unlist Market research desk' })).toBeInTheDocument()
  })
})
