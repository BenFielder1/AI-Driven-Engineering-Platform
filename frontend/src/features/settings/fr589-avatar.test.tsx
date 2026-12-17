import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { avatarRejectionMessage, errorMessages } from '../../lib/errors'
import { authDb, signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { renderRoute } from '../../test/render'
import { checkAvatarFile } from './avatar-section'

const PNG_BYTES = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 0])
const png = (name = 'me.png') => new File([PNG_BYTES], name, { type: 'image/png' })
const sidebar = () => screen.getByRole('complementary', { name: 'Sidebar' })
const picture = () => screen.getByRole('region', { name: 'Picture' })

async function openProfile() {
  const utils = await renderRoute('/settings/profile')
  await screen.findByRole('heading', { level: 1, name: 'Profile' })
  return { ...utils, user: userEvent.setup({ applyAccept: false }) }
}

describe('FR-589: profile picture', () => {
  it('FR589_client_checks: JPEG, PNG or WebP up to 2 MB; anything else is refused before sending', () => {
    expect(checkAvatarFile({ size: 1000, type: 'image/png' })).toBeNull()
    expect(checkAvatarFile({ size: 2 * 1024 * 1024, type: 'image/webp' })).toBeNull()
    expect(checkAvatarFile({ size: 2 * 1024 * 1024 + 1, type: 'image/jpeg' })).toBe(avatarRejectionMessage('too_large'))
    expect(checkAvatarFile({ size: 1000, type: 'image/gif' })).toBe(avatarRejectionMessage('unsupported_type'))
    expect(checkAvatarFile({ size: 1000, type: 'image/svg+xml' })).toBe(avatarRejectionMessage('unsupported_type'))
    expect(checkAvatarFile({ size: 0, type: 'image/png' })).toBe(avatarRejectionMessage('empty'))
  })

  it('FR589_copy: AVATAR_INVALID says the rule, then the reason', () => {
    expect(errorMessages.AVATAR_INVALID).toBe('Use a JPEG, PNG or WebP picture up to 2 MB.')
    expect(avatarRejectionMessage('animated')).toBe('Use a JPEG, PNG or WebP picture up to 2 MB. Animated pictures can’t be used.'.replace('’', "'"))
    expect(avatarRejectionMessage('something_new')).toBe(errorMessages.AVATAR_INVALID)
  })

  it('FR589_initials: without a picture, initials show in the sidebar and on Profile', async () => {
    signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
    await openProfile()

    expect(within(sidebar()).getByTestId('user-avatar-initials')).toHaveTextContent('AL')
    expect(within(picture()).getByRole('img', { name: 'Your initials' })).toHaveTextContent('AL')
    expect(within(picture()).queryByRole('button', { name: 'Remove picture' })).not.toBeInTheDocument()
  })

  it('FR589_upload: choose, preview, save; the picture then shows in the sidebar and on Profile', async () => {
    signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
    const { user } = await openProfile()

    await user.upload(within(picture()).getByLabelText('Upload a picture'), png())
    const preview = await within(picture()).findByRole('img', { name: 'Preview of your new picture' })
    expect(preview.getAttribute('src')).toMatch(/^data:image\/png;base64,/)
    expect(authDb.users[0]?.avatarUrl).toBeNull()

    await user.click(within(picture()).getByRole('button', { name: 'Save picture' }))
    expect(await screen.findByText('Picture saved.')).toBeInTheDocument()

    const url = authDb.users[0]?.avatarUrl
    expect(url).toMatch(/^\/api\/avatars\/[0-9a-f]{64}$/)
    await waitFor(() => {
      expect(within(sidebar()).getByTestId('user-avatar-picture')).toHaveAttribute('src', url)
    })
    expect(within(picture()).getByRole('img', { name: 'Your picture' })).toHaveAttribute('src', url)
  })

  it('FR589_remove: Remove picture goes back to initials', async () => {
    signInAs({ name: 'Ada Lovelace', systemRole: 'user', avatarUrl: `/api/avatars/${'a'.repeat(64)}` })
    const { user } = await openProfile()

    await user.click(within(picture()).getByRole('button', { name: 'Remove picture' }))
    expect(await screen.findByText('Picture removed. Your initials show instead.')).toBeInTheDocument()
    expect(authDb.users[0]?.avatarUrl).toBeNull()
    await waitFor(() => {
      expect(within(sidebar()).getByTestId('user-avatar-initials')).toHaveTextContent('AL')
    })
  })

  it('FR589_client_refusal: a GIF or a file over 2 MB is refused without a request', async () => {
    signInAs({ systemRole: 'user' })
    const { user } = await openProfile()

    await user.upload(within(picture()).getByLabelText('Upload a picture'), new File(['GIF89a'], 'me.gif', { type: 'image/gif' }))
    expect(await within(picture()).findByRole('alert')).toHaveTextContent(avatarRejectionMessage('unsupported_type'))

    const big = new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.png', { type: 'image/png' })
    await user.upload(within(picture()).getByLabelText('Upload a picture'), big)
    expect(await within(picture()).findByText(avatarRejectionMessage('too_large'))).toBeInTheDocument()
    expect(authDb.avatarUploads.size).toBe(0)
  })

  it('FR589_server_refusal: a file named me.png holding SVG is AVATAR_INVALID, and nothing is stored', async () => {
    signInAs({ systemRole: 'user' })
    // The server reads the bytes, not the name (jsdom can't send them, so the mock is told what it finds).
    authDb.nextAvatarRejection = 'unsupported_type'
    const { user } = await openProfile()

    const svg = new File(['<svg xmlns="http://www.w3.org/2000/svg"/>'], 'me.png', { type: 'image/png' })
    await user.upload(within(picture()).getByLabelText('Upload a picture'), svg)
    await user.click(await within(picture()).findByRole('button', { name: 'Save picture' }))

    expect(await within(picture()).findByText(avatarRejectionMessage('unsupported_type'))).toBeInTheDocument()
    expect(authDb.users[0]?.avatarUrl).toBeNull()
  })

  it('FR589_rate_limited: 429 RATE_LIMITED names the wait', async () => {
    signInAs({ systemRole: 'user' })
    server.use(http.put('*/api/me/avatar', () => problem(429, 'RATE_LIMITED', 'Too many uploads.', { headers: { 'Retry-After': '120' } })))
    const { user } = await openProfile()

    await user.upload(within(picture()).getByLabelText('Upload a picture'), png())
    await user.click(await within(picture()).findByRole('button', { name: 'Save picture' }))

    expect(await within(picture()).findByText(/You've changed your picture several times recently\..*try again in 2 minutes\./i)).toBeInTheDocument()
  })

  it('FR589_focus: focus moves to Save after choosing a file, and to the Picture heading after Save or Cancel', async () => {
    signInAs({ systemRole: 'user' })
    const { user } = await openProfile()
    const heading = within(picture()).getByRole('heading', { level: 2, name: 'Picture' })

    await user.upload(within(picture()).getByLabelText('Upload a picture'), png())
    const save = await within(picture()).findByRole('button', { name: 'Save picture' })
    await waitFor(() => {
      expect(save).toHaveFocus()
    })

    await user.click(within(picture()).getByRole('button', { name: 'Cancel' }))
    await waitFor(() => {
      expect(heading).toHaveFocus()
    })

    await user.upload(within(picture()).getByLabelText('Upload a picture'), png())
    await user.click(await within(picture()).findByRole('button', { name: 'Save picture' }))
    await screen.findByRole('button', { name: 'Remove picture' })
    await waitFor(() => {
      expect(heading).toHaveFocus()
    })
    expect(document.body).not.toHaveFocus()
  })
})
