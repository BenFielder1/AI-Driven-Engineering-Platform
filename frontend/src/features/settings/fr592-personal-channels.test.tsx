import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { signInAs } from '../../mocks/handlers/auth'
import { MAX_PERSONAL_CHANNELS, notificationSettingsDb, rulesDto, seedPersonalChannel } from '../../mocks/handlers/notification-settings'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { requestsTo } from '../../test/project-settings'
import { renderRoute } from '../../test/render'

const SLACK_URL = 'https://hooks.slack.com/services/T000/B000/secret'

async function openChannels() {
  const utils = await renderRoute('/settings/notifications')
  await screen.findByRole('heading', { level: 1, name: 'Notifications' })
  const section = await screen.findByRole('region', { name: 'Personal channels' })
  await waitFor(() => {
    expect(within(section).queryByText(/^Loading/)).not.toBeInTheDocument()
  })
  return { ...utils, section, user: userEvent.setup() }
}

const form = () => screen.getByRole('form', { name: /personal channel|^Edit / })

describe('FR-592: personal channels', () => {
  it('FR592_no_channels: the empty state, the count and the one-message rule', async () => {
    signInAs({ systemRole: 'user' })
    const { section } = await openChannels()

    expect(within(section).getByText('No personal channels yet')).toBeInTheDocument()
    expect(within(section).getByText(`0 of ${String(MAX_PERSONAL_CHANNELS)} personal channels.`)).toBeInTheDocument()
    expect(within(section).getByText(/One event never reaches the same address twice/)).toBeInTheDocument()
  })

  it('FR592_create_email: adds an email channel with the picked events, marking those for Owners only', async () => {
    signInAs({ systemRole: 'user' })
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Add personal channel' }))
    const f = form()
    expect(within(f).getByRole('combobox', { name: 'Type' })).toHaveFocus()
    expect(within(f).getByRole('checkbox', { name: 'Gate opened' })).toHaveAccessibleDescription('Owners only')
    expect(within(f).getByRole('checkbox', { name: 'Run failed' })).not.toHaveAccessibleDescription()
    await user.type(within(f).getByLabelText('Email address'), 'sam@example.com')
    await user.click(within(f).getByRole('checkbox', { name: 'Gate opened' }))
    await user.click(within(f).getByRole('checkbox', { name: 'Run failed' }))
    await user.click(within(f).getByRole('button', { name: 'Add channel' }))

    expect(await screen.findByText('Channel added.')).toBeInTheDocument()
    expect(requestsTo('POST', '/api/me/notification-channels')[0]?.body).toEqual({
      type: 'email',
      target: 'sam@example.com',
      events: ['gate_required', 'run_failed'],
    })
    const list = await screen.findByRole('list', { name: 'Your personal channels' })
    expect(within(list).getByText('Email (sam@example.com)')).toBeInTheDocument()
    expect(within(list).getByText('2 events: Gate opened, Run failed')).toBeInTheDocument()
  })

  it('FR592_create_slack: the Slack URL is sent as the secret and only its host is shown again', async () => {
    signInAs({ systemRole: 'user' })
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Add personal channel' }))
    const f = form()
    await user.selectOptions(within(f).getByRole('combobox', { name: 'Type' }), 'slack')
    expect(within(f).queryByLabelText('Email address')).not.toBeInTheDocument()
    await user.type(within(f).getByLabelText('Slack webhook URL'), SLACK_URL)
    await user.click(within(f).getByRole('checkbox', { name: 'Gate opened' }))
    await user.click(within(f).getByRole('button', { name: 'Add channel' }))

    expect(await screen.findByText('Channel added.')).toBeInTheDocument()
    expect(requestsTo('POST', '/api/me/notification-channels')[0]?.body).toEqual({ type: 'slack', secret: SLACK_URL, events: ['gate_required'] })
    expect(await screen.findByText('Slack (hooks.slack.com/…)')).toBeInTheDocument()
    expect(screen.queryByText(SLACK_URL)).not.toBeInTheDocument()
  })

  it('FR592_client_checks: the project channel’s address copy, and at least one event', async () => {
    signInAs({ systemRole: 'user' })
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Add personal channel' }))
    const f = form()
    await user.type(within(f).getByLabelText('Email address'), 'not-an-address')
    await user.click(within(f).getByRole('button', { name: 'Add channel' }))

    expect(await within(f).findByRole('link', { name: 'Enter a valid email address.' })).toBeInTheDocument()
    expect(within(f).getByRole('link', { name: 'Choose at least one event.' })).toBeInTheDocument()

    await user.selectOptions(within(f).getByRole('combobox', { name: 'Type' }), 'webhook')
    await user.clear(within(f).getByLabelText('Webhook URL'))
    await user.type(within(f).getByLabelText('Webhook URL'), 'http://example.com/hook')
    await user.click(within(f).getByRole('button', { name: 'Add channel' }))
    expect(await within(f).findByRole('link', { name: 'Enter an https:// URL.' })).toBeInTheDocument()
    expect(within(f).getByRole('link', { name: 'Enter a signing key: webhook bodies are always HMAC-signed.' })).toBeInTheDocument()
    expect(requestsTo('POST', '/api/me/notification-channels')).toHaveLength(0)
  })

  it('FR592_server_errors_mapped: VALIDATION at `target` shows on the address field', async () => {
    signInAs({ systemRole: 'user' })
    server.use(
      http.post('*/api/me/notification-channels', () =>
        problem(400, 'VALIDATION', 'The channel is invalid.', { errors: { target: ['That host isn’t allowed.'] } }),
      ),
    )
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Add personal channel' }))
    const f = form()
    await user.selectOptions(within(f).getByRole('combobox', { name: 'Type' }), 'webhook')
    await user.type(within(f).getByLabelText('Webhook URL'), 'https://10.0.0.1/hook')
    await user.type(within(f).getByLabelText('Signing key'), 'key-123')
    await user.click(within(f).getByRole('checkbox', { name: 'Run failed' }))
    await user.click(within(f).getByRole('button', { name: 'Add channel' }))

    await waitFor(() => {
      expect(within(f).getByLabelText('Webhook URL')).toHaveAccessibleDescription(/That host isn’t allowed\./)
    })
  })

  it('FR592_limit_exceeded: a 409 LIMIT_EXCEEDED is explained with the instance’s limit', async () => {
    const me = signInAs({ systemRole: 'user' })
    const rules = rulesDto(me.id)
    server.use(
      http.get('*/api/me/notification-rules', () => HttpResponse.json<Schemas['NotificationRulesDto']>({ ...rules, maxPersonalChannels: 3 })),
      http.post('*/api/me/notification-channels', () => problem(409, 'LIMIT_EXCEEDED', 'At most 3.')),
    )
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Add personal channel' }))
    const f = form()
    await user.type(within(f).getByLabelText('Email address'), 'sam@example.com')
    await user.click(within(f).getByRole('checkbox', { name: 'Run failed' }))
    await user.click(within(f).getByRole('button', { name: 'Add channel' }))

    expect(await within(f).findByText('You can have at most 3 personal channels. Remove one first.')).toBeInTheDocument()
  })

  it('FR592_limit_reached: at the limit, Add is disabled with the reason', async () => {
    signInAs({ systemRole: 'user' })
    for (let i = 0; i < MAX_PERSONAL_CHANNELS; i++) {
      seedPersonalChannel({ target: `sam+${String(i)}@example.com` })
    }
    const { section } = await openChannels()

    const add = within(section).getByRole('button', { name: 'Add personal channel' })
    expect(add).toBeDisabled()
    expect(add).toHaveAccessibleDescription('You have 5 of 5 personal channels. Remove one to add another.')
  })

  it('FR592_fifth_channel_focus: adding the last allowed channel moves focus to its row, not the disabled Add', async () => {
    signInAs({ systemRole: 'user' })
    for (let i = 0; i < MAX_PERSONAL_CHANNELS - 1; i++) {
      seedPersonalChannel({ target: `sam+${String(i)}@example.com` })
    }
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Add personal channel' }))
    const f = form()
    await user.type(within(f).getByLabelText('Email address'), 'last@example.com')
    await user.click(within(f).getByRole('checkbox', { name: 'Run failed' }))
    await user.click(within(f).getByRole('button', { name: 'Add channel' }))

    await waitFor(() => {
      expect(within(section).getByText('Email (last@example.com)')).toHaveFocus()
    })
    expect(within(section).getByRole('button', { name: 'Add personal channel' })).toBeDisabled()
  })

  it('FR592_no_events_hint: a channel saved with no events (through the API) says one is needed to save it', async () => {
    signInAs({ systemRole: 'user' })
    seedPersonalChannel({ type: 'email', target: 'sam@example.com', events: [] })
    const { section, user } = await openChannels()

    expect(within(section).getByText('No events picked, so it gets nothing yet.')).toBeInTheDocument()
    await user.click(within(section).getByRole('button', { name: 'Edit Email (sam@example.com)' }))
    expect(within(form()).getByText(/It has no events yet: pick at least one to save it\./)).toBeInTheDocument()
    await user.click(within(form()).getByRole('button', { name: 'Save channel' }))
    expect(await within(form()).findByRole('link', { name: 'Choose at least one event.' })).toBeInTheDocument()
  })

  it('FR592_masked_slack_edit: saving without replacing the URL never sends the masked target back', async () => {
    signInAs({ systemRole: 'user' })
    const slack = seedPersonalChannel({ type: 'slack', url: SLACK_URL, events: ['gate_required'] })
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Edit Slack (hooks.slack.com/…)' }))
    let f = form()
    // No address field to start at: focus goes to the events.
    expect(within(f).getByRole('checkbox', { name: 'Gate opened' })).toHaveFocus()
    expect(within(f).getByText('hooks.slack.com/…')).toBeInTheDocument()
    expect(within(f).queryByRole('combobox', { name: 'Type' })).not.toBeInTheDocument()
    await user.click(within(f).getByRole('checkbox', { name: 'Run failed' }))
    await user.click(within(f).getByRole('button', { name: 'Save channel' }))

    expect(await screen.findByText('Channel saved.')).toBeInTheDocument()
    expect(requestsTo('PATCH', `/api/me/notification-channels/${slack.id}`)[0]?.body).toEqual({ events: ['gate_required', 'run_failed'] })
    expect(notificationSettingsDb.channels[0]?.secret).toBe(SLACK_URL)

    // Replacing it sends the new URL as the secret, and still no target.
    await user.click(within(section).getByRole('button', { name: 'Edit Slack (hooks.slack.com/…)' }))
    f = form()
    await user.click(within(f).getByRole('button', { name: 'Replace Slack webhook URL' }))
    await user.type(within(f).getByLabelText('New Slack webhook URL'), 'https://hooks.slack.com/services/T1/B1/new')
    await user.click(within(f).getByRole('button', { name: 'Save channel' }))

    await waitFor(() => {
      expect(requestsTo('PATCH', `/api/me/notification-channels/${slack.id}`)).toHaveLength(2)
    })
    expect(requestsTo('PATCH', `/api/me/notification-channels/${slack.id}`)[1]?.body).toEqual({
      events: ['gate_required', 'run_failed'],
      secret: 'https://hooks.slack.com/services/T1/B1/new',
    })
  })

  it('FR592_edit_email: an email channel sends its address and events; a webhook keeps its saved key', async () => {
    signInAs({ systemRole: 'user' })
    const mail = seedPersonalChannel({ type: 'email', target: 'sam@example.com', events: ['run_failed'] })
    const hook = seedPersonalChannel({ type: 'webhook', target: 'https://example.com/hook', events: ['run_failed'] })
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Edit Email (sam@example.com)' }))
    let f = form()
    await user.clear(within(f).getByLabelText('Email address'))
    await user.type(within(f).getByLabelText('Email address'), 'sam@work.example')
    await user.click(within(f).getByRole('button', { name: 'Save channel' }))
    expect(await screen.findByText('Email (sam@work.example)')).toBeInTheDocument()
    expect(requestsTo('PATCH', `/api/me/notification-channels/${mail.id}`)[0]?.body).toEqual({
      events: ['run_failed'],
      target: 'sam@work.example',
    })

    await user.click(within(section).getByRole('button', { name: 'Edit Webhook (https://example.com/hook)' }))
    f = form()
    await user.click(within(f).getByRole('button', { name: 'Save channel' }))
    await waitFor(() => {
      expect(requestsTo('PATCH', `/api/me/notification-channels/${hook.id}`)).toHaveLength(1)
    })
    expect(requestsTo('PATCH', `/api/me/notification-channels/${hook.id}`)[0]?.body).toEqual({
      events: ['run_failed'],
      target: 'https://example.com/hook',
    })
  })

  it('FR592_delete_with_confirm: Remove asks first, then deletes', async () => {
    signInAs({ systemRole: 'user' })
    const mail = seedPersonalChannel({ type: 'email', target: 'sam@example.com' })
    const { section, user } = await openChannels()

    await user.click(within(section).getByRole('button', { name: 'Remove Email (sam@example.com)' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Remove this channel?' })
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(requestsTo('DELETE', `/api/me/notification-channels/${mail.id}`)).toHaveLength(0)

    await user.click(within(section).getByRole('button', { name: 'Remove Email (sam@example.com)' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Remove channel' }))

    expect(await within(section).findByText('No personal channels yet')).toBeInTheDocument()
    expect(requestsTo('DELETE', `/api/me/notification-channels/${mail.id}`)).toHaveLength(1)
  })

  it('FR592_test_send: shows whether the message was sent, why not, and the rate limit', async () => {
    signInAs({ systemRole: 'user' })
    seedPersonalChannel({ type: 'email', target: 'sam@example.com' })
    const { section, user } = await openChannels()
    const send = () => user.click(within(section).getByRole('button', { name: 'Send a test to Email (sam@example.com)' }))

    await send()
    expect(await within(section).findByText('Test message sent.')).toBeInTheDocument()

    notificationSettingsDb.testResult = { sent: false, error: 'The mail server refused the address.' } satisfies Schemas['PersonalNotificationChannelTestDto']
    await send()
    expect(await within(section).findByText("The test message wasn't sent: The mail server refused the address.")).toBeInTheDocument()

    server.use(
      http.post('*/api/me/notification-channels/:id/test', () =>
        problem(429, 'RATE_LIMITED', 'Too many test messages.', { headers: { 'Retry-After': '30' } }),
      ),
    )
    await send()
    expect(
      await within(section).findByText(
        "You've sent several test messages in the last minute. Wait a moment, then try again. You can try again in 30 seconds.",
      ),
    ).toBeInTheDocument()
  })

  it('FR592_test_not_found: a channel removed elsewhere refreshes the list, as the copy says', async () => {
    signInAs({ systemRole: 'user' })
    seedPersonalChannel({ type: 'email', target: 'sam@example.com' })
    const { section, user } = await openChannels()

    notificationSettingsDb.channels = []
    await user.click(within(section).getByRole('button', { name: 'Send a test to Email (sam@example.com)' }))

    expect(await within(section).findByText('No personal channels yet')).toBeInTheDocument()
  })
})
