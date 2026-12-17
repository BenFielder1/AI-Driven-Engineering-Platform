import { readFileSync } from 'node:fs'
import path from 'node:path'

import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { signInAs } from '../../mocks/handlers/auth'
import { notificationSettingsDb, rulesDto, seedPersonalChannel } from '../../mocks/handlers/notification-settings'
import { notificationsDb } from '../../mocks/handlers/notifications'
import { problem } from '../../mocks/handlers/problem'
import { seedEngineProject, seedProject } from '../../mocks/handlers/projects'
import { server } from '../../mocks/server'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { requestsTo } from '../../test/project-settings'
import { renderRoute } from '../../test/render'
import { describeAccountEvent } from '../admin/account-event-summary'
import { ruleEventCopy, ruleGroupLabels } from './notification-labels'

async function openNotifications() {
  const utils = await renderRoute('/settings/notifications')
  await screen.findByRole('heading', { level: 1, name: 'Notifications' })
  await screen.findByRole('region', { name: 'What you hear about' })
  return { ...utils, user: userEvent.setup() }
}

const inApp = (label: string) => screen.getByRole('switch', { name: `In app: ${label}` })
const email = (label: string) => screen.getByRole('combobox', { name: `Email: ${label}` })
const rowOf = (label: string) => {
  const cell = screen.getByRole('rowheader', { name: new RegExp(`^${label}`) })
  const row = cell.closest('tr')
  if (!row) {
    throw new Error(`no row for ${label}`)
  }
  return row
}
const putBodies = () => requestsTo('PUT', '/api/me/notification-rules').map((r) => r.body as Schemas['UpdateNotificationRulesRequest'])

describe('FR-591: Settings → Notifications rules', () => {
  it('FR591_render_from_groups: the table is built from the groups the API sends, with no list of its own', async () => {
    const me = signInAs({ systemRole: 'user' })
    const full = rulesDto(me.id)
    const runs = full.groups.find((g) => g.group === 'runs')
    if (!runs) {
      throw new Error('no runs group')
    }
    server.use(
      http.get('*/api/me/notification-rules', () =>
        HttpResponse.json<Schemas['NotificationRulesDto']>({ ...full, groups: [{ ...runs, events: runs.events.slice(0, 2) }] }),
      ),
    )
    await openNotifications()

    const rules = screen.getByRole('region', { name: 'What you hear about' })
    expect(within(rules).getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Runs'])
    expect(within(rules).getAllByRole('switch').map((s) => s.getAttribute('aria-label'))).toEqual(['In app: Run failed', 'In app: Tracker import failed'])
    expect(within(rules).queryByRole('switch', { name: 'In app: Gate opened' })).not.toBeInTheDocument()
  })

  it('FR591_defaults: §4.142 groups in order, failures at once and the rest in the digest', async () => {
    signInAs({ systemRole: 'user' })
    await openNotifications()

    const rules = screen.getByRole('region', { name: 'What you hear about' })
    expect(within(rules).getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual([
      'Waiting for you',
      'Runs',
      'Releases and deployments',
      'Connections and account',
      'Security',
    ])
    expect(inApp('Gate opened')).toBeChecked()
    expect(email('Gate opened')).toHaveValue('now')
    expect(email('Run failed')).toHaveValue('now')
    expect(email('Run finished')).toHaveValue('digest')
    expect(email('Released')).toHaveValue('digest')
    expect(screen.getByText(/The daily digest goes out at 08:00 in your time zone/)).toBeInTheDocument()
  })

  it('FR591_save_sends_the_whole_table: every event is sent, changes and unchanged rows alike', async () => {
    const me = signInAs({ systemRole: 'user' })
    const { user } = await openNotifications()

    await user.selectOptions(email('Run finished'), 'now')
    await user.click(inApp('Gate reminder'))
    await user.selectOptions(email('Gate reminder'), 'off')
    await user.click(screen.getByRole('button', { name: 'Save notification rules' }))

    expect(await screen.findByText('Notification rules saved.')).toBeInTheDocument()
    const [body] = putBodies()
    const all = rulesDto(me.id).groups.flatMap((g) => g.events)
    expect(body?.rules).toHaveLength(all.length)
    expect(body?.rules.map((r) => r.event)).toEqual(all.map((r) => r.event))
    expect(body?.rules).toContainEqual({ event: 'run_finished', inApp: true, email: 'now' })
    expect(body?.rules).toContainEqual({ event: 'gate_reminder', inApp: false, email: 'off' })
    expect(body?.rules).toContainEqual({ event: 'password_changed', inApp: true, email: 'now' })
    expect(notificationSettingsDb.rules.get(me.id)?.get('run_finished')).toEqual({ inApp: true, email: 'now' })
    expect(inApp('Gate reminder')).not.toBeChecked()
  })

  it('FR591_digest_needs_in_app: turning the notice off on a digest row is blocked before sending', async () => {
    signInAs({ systemRole: 'user' })
    const { user } = await openNotifications()

    await user.click(inApp('Run finished'))
    expect(email('Run finished')).toHaveAccessibleDescription(/The daily digest lists in-app notices/)
    expect(email('Run finished')).toHaveAttribute('aria-invalid', 'true')
    // The switch is described by the message too, and the message sits in a live region.
    expect(inApp('Run finished')).toHaveAccessibleDescription(/The daily digest lists in-app notices/)
    expect(screen.getByText(/^The daily digest lists in-app notices/).parentElement).toHaveAttribute('aria-live', 'polite')
    expect(email('Run finished')).toBeEnabled()
    await user.click(screen.getByRole('button', { name: 'Save notification rules' }))

    const summary = await screen.findByRole('alert')
    expect(within(summary).getByRole('link', { name: /Run finished: The daily digest lists in-app notices/ })).toHaveAttribute(
      'href',
      '#rule-run_finished-email',
    )
    expect(putBodies()).toHaveLength(0)

    await user.selectOptions(email('Run finished'), 'off')
    expect(email('Run finished')).not.toHaveAttribute('aria-invalid')
    await user.click(screen.getByRole('button', { name: 'Save notification rules' }))
    expect(await screen.findByText('Notification rules saved.')).toBeInTheDocument()
    expect(putBodies()[0]?.rules).toContainEqual({ event: 'run_finished', inApp: false, email: 'off' })
  })

  it('FR591_server_errors_mapped: a VALIDATION error at rules[i].email shows on that event’s row', async () => {
    signInAs({ systemRole: 'user' })
    server.use(
      http.put('*/api/me/notification-rules', () =>
        problem(400, 'VALIDATION', 'The notification rules are invalid.', {
          errors: { 'rules[9].email': ['The digest lists in-app notices: turn the in-app notice on, or choose now or off.'] },
        }),
      ),
    )
    const { user } = await openNotifications()

    await user.click(screen.getByRole('button', { name: 'Save notification rules' }))

    // rules[9] is the tenth event sent: Run failed, the first of Runs.
    await waitFor(() => {
      expect(email('Run failed')).toHaveAccessibleDescription(/turn the in-app notice on/)
    })
    expect(email('Run failed')).toHaveAttribute('aria-invalid', 'true')
  })

  it('FR591_forbidden_copy: a 403 (not a browser session) says why', async () => {
    signInAs({ systemRole: 'user' })
    server.use(http.put('*/api/me/notification-rules', () => problem(403, 'FORBIDDEN', 'Browser session only.')))
    const { user } = await openNotifications()

    await user.click(screen.getByRole('button', { name: 'Save notification rules' }))
    expect(await screen.findByText('Notification rules can only be changed from a signed-in browser session.')).toBeInTheDocument()
  })

  it('FR591_email_not_set_up: without SMTP the notice says so and the email choices are disabled', async () => {
    signInAs({ systemRole: 'user' })
    notificationSettingsDb.emailStatus = 'smtp_not_configured'
    await openNotifications()

    expect(screen.getByText('Email isn’t set up on this instance')).toBeInTheDocument()
    expect(email('Gate opened')).toBeDisabled()
    expect(email('Gate opened')).toHaveValue('now')
    expect(inApp('Gate opened')).toBeEnabled()
  })

  it('FR591_digest_off_without_email: with email unavailable, turning a digest row’s notice off turns its email off too', async () => {
    signInAs({ systemRole: 'user' })
    notificationSettingsDb.emailStatus = 'smtp_not_configured'
    const { user } = await openNotifications()

    await user.click(inApp('Run finished'))
    expect(email('Run finished')).toHaveValue('off')
    expect(email('Run finished')).not.toHaveAttribute('aria-invalid')
    await user.click(screen.getByRole('button', { name: 'Save notification rules' }))

    expect(await screen.findByText('Notification rules saved.')).toBeInTheDocument()
    expect(putBodies()[0]?.rules).toContainEqual({ event: 'run_finished', inApp: false, email: 'off' })
  })

  it('FR591_email_not_verified: an unverified address is named, with a link to Profile', async () => {
    signInAs({ systemRole: 'user' })
    notificationSettingsDb.emailStatus = 'address_not_verified'
    await openNotifications()

    expect(screen.getByText('Verify your email address to get emails')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Verify it in Profile' })).toHaveAttribute('href', '/settings/profile')
    expect(email('Run failed')).toBeDisabled()
  })

  it('FR591_locked_and_actionable_rows: Security is read-only with its reason; decisions are marked Owners only', async () => {
    signInAs({ systemRole: 'user' })
    await openNotifications()

    const password = rowOf('Password changed')
    expect(within(password).queryByRole('switch')).not.toBeInTheDocument()
    expect(within(password).queryByRole('combobox')).not.toBeInTheDocument()
    expect(within(password).getByText('Always on')).toBeInTheDocument()
    expect(within(password).getByText(/Security notices are always on/)).toBeInTheDocument()
    expect(within(rowOf('Gate opened')).getByText('Owners only')).toBeInTheDocument()
    expect(within(rowOf('Budget reached')).queryByText('Owners only')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Reset Security to defaults' })).not.toBeInTheDocument()
  })

  it('FR591_reset_to_defaults: a group’s reset brings back its defaults; the overall reset does every group', async () => {
    signInAs({ systemRole: 'user' })
    const { user } = await openNotifications()

    await user.selectOptions(email('Run finished'), 'off')
    await user.click(inApp('Gate opened'))
    await user.click(screen.getByRole('button', { name: 'Reset Runs to defaults' }))
    expect(email('Run finished')).toHaveValue('digest')
    expect(inApp('Gate opened')).not.toBeChecked()

    await user.click(screen.getByRole('button', { name: 'Reset all to defaults' }))
    expect(inApp('Gate opened')).toBeChecked()
  })

  it('FR591_mutes_kept: a type muted in 1.0.0 shows off in the app and by email', async () => {
    const me = signInAs({ systemRole: 'user' })
    notificationsDb.muted.set(me.id, ['rollback'])
    await openNotifications()

    expect(inApp('Rolled back')).not.toBeChecked()
    expect(email('Rolled back')).toHaveValue('off')
  })

  it('FR591_nav_names: the sidebar says "Notification settings", the section nav and breadcrumb "Notifications"', async () => {
    signInAs({ systemRole: 'user' })
    await openNotifications()

    const current = document.querySelectorAll('a[aria-current="page"]')
    expect(current).toHaveLength(1)
    expect(within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: 'Notification settings' })).toBe(current[0])
    expect(within(screen.getByRole('navigation', { name: 'Settings' })).getByRole('link', { name: 'Notifications' })).toHaveAttribute(
      'aria-current',
      'true',
    )
    expect(within(screen.getByRole('navigation', { name: 'Breadcrumb' })).getByText('Notifications')).toBeInTheDocument()
  })

  it('FR591_more_projects: past the first 100 of a kind, the rest are counted with a link to the list', async () => {
    const me = signInAs({ systemRole: 'user' })
    for (let i = 0; i < 102; i++) {
      seedProject({ name: `Project ${String(i).padStart(3, '0')}`, slug: `p-${String(i)}`, members: [{ userId: me.id, role: 'viewer' }] })
    }
    await openNotifications()

    const more = await screen.findByRole('list', { name: 'More projects' })
    expect(more).toHaveTextContent('And 2 more not shown here.')
    expect(within(more).getByRole('link', { name: 'See all Build projects' })).toHaveAttribute('href', '/build')
  })

  it('FR591_mute_list_left_profile: Profile no longer has the notification preferences', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/settings/profile')
    await screen.findByRole('heading', { level: 1, name: 'Profile' })

    expect(screen.queryByRole('region', { name: 'Notification preferences' })).not.toBeInTheDocument()
    expect(screen.queryByText('Show in my notification centre')).not.toBeInTheDocument()
  })

  it('FR591_project_links: each project the user owns links to its own channel settings', async () => {
    const me = signInAs({ systemRole: 'user' })
    const build = seedProject({ name: 'Inventory tracker', members: [{ userId: me.id, role: 'owner' }] })
    const engine = seedEngineProject({ name: 'Coaching', members: [{ userId: me.id, role: 'owner' }] })
    seedProject({ name: 'Billing', slug: 'billing', members: [{ userId: me.id, role: 'viewer' }] })
    await openNotifications()

    const list = await screen.findByRole('list', { name: 'Your projects' })
    expect(within(list).getByRole('link', { name: 'Inventory tracker notification settings' })).toHaveAttribute(
      'href',
      `/build/${build.id}/settings/notifications`,
    )
    expect(within(list).getByRole('link', { name: 'Coaching notification settings' })).toHaveAttribute(
      'href',
      `/engine/${engine.id}/settings/notifications`,
    )
    const billing = within(list).getByText('Billing').closest('li')
    expect(billing).toHaveTextContent('Set by its Owners')
  })

  it('FR591_labels_cover_every_event: each NotificationRuleEvent and group in the contract has copy', () => {
    const contract = JSON.parse(readFileSync(path.resolve(process.cwd(), '../backend/openapi/api.json'), 'utf8')) as {
      components: { schemas: Record<string, { enum?: string[] }> }
    }
    const events = contract.components.schemas.NotificationRuleEvent?.enum ?? []
    const groups = contract.components.schemas.NotificationRuleGroup?.enum ?? []
    expect(events.length).toBeGreaterThan(30)
    expect(Object.keys(ruleEventCopy).sort()).toEqual([...events].sort())
    expect(Object.keys(ruleGroupLabels).sort()).toEqual([...groups].sort())
    for (const copy of Object.values(ruleEventCopy)) {
      expect(copy.label).not.toBe('')
      expect(copy.description).toMatch(/\.$/)
    }
  })

  it('FR592_audit_label: NOTIFICATION_CHANNEL_CHANGED is worded for the admin log, without an address', () => {
    expect(describeAccountEvent({ type: 'NOTIFICATION_CHANNEL_CHANGED', payload: { type: 'slack', change: 'created' } })).toBe(
      'Personal notification channel added (Slack)',
    )
    expect(describeAccountEvent({ type: 'NOTIFICATION_CHANNEL_CHANGED', payload: { type: 'webhook', change: 'deleted' } })).toBe(
      'Personal notification channel removed (Webhook)',
    )
    expect(describeAccountEvent({ type: 'NOTIFICATION_CHANNEL_CHANGED', payload: { change: 'updated' } })).toBe(
      'Personal notification channel changed',
    )
    expect(describeAccountEvent({ type: 'RUN_FAILED', payload: {} })).toBeNull()
  })

  for (const theme of THEMES) {
    it(`FR591_axe_${theme}: /settings/notifications has no axe violations in the ${theme} theme`, async () => {
      setTheme(theme)
      signInAs({ systemRole: 'user' })
      notificationSettingsDb.emailStatus = 'address_not_verified'
      seedPersonalChannel({ type: 'slack', events: ['gate_required', 'run_failed'] })
      const { container } = await openNotifications()
      await screen.findByRole('list', { name: 'Your personal channels' })
      await waitFor(() => {
        expect(screen.queryAllByText(/^Loading\b/)).toHaveLength(0)
      })
      expect(await axeViolations(container)).toEqual([])
    })
  }
})
