import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { seedProject } from '../../../mocks/handlers/projects'
import { settingsSectionLinks, signInAsOwner } from '../../../test/project-settings'
import { renderRoute } from '../../../test/render'

describe('Settings secondary nav (SPEC §7.2)', () => {
  it('FR53_settings_nav: /settings redirects to /settings/general and the Owner sees every section', async () => {
    signInAsOwner()
    const project = seedProject()
    const { router } = await renderRoute(`/build/${project.id}/settings`)

    await screen.findByRole('navigation', { name: 'Settings sections' })
    expect(router.state.location.pathname).toBe(`/build/${project.id}/settings/general`)
    expect(settingsSectionLinks().map((l) => l.textContent)).toEqual([
      'General',
      'Members',
      'Git',
      'Stack',
      'LLM',
      'Execution',
      'Deployment',
      'Notifications',
      'Danger zone',
    ])
    expect(screen.getByRole('link', { name: 'General', current: true })).toBeInTheDocument()
  })

  it('FR53_settings_nav: a 0.1.0 ?tab= link lands on its section, and the links are sub-routes', async () => {
    signInAsOwner()
    const project = seedProject()
    const { router } = await renderRoute(`/build/${project.id}/settings?tab=git`)

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/build/${project.id}/settings/git`)
    })
    expect(await screen.findByRole('link', { name: 'Git', current: true })).toBeInTheDocument()

    await userEvent.setup().click(screen.getByRole('link', { name: 'Members' }))
    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/build/${project.id}/settings/members`)
    })
    expect(screen.getByRole('link', { name: 'Members', current: true })).toBeInTheDocument()
  })

  it('FR53_settings_nav: an unknown section falls back to General', async () => {
    signInAsOwner()
    const project = seedProject()
    const { router } = await renderRoute(`/build/${project.id}/settings/nope`)

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/build/${project.id}/settings/general`)
    })
  })
})
