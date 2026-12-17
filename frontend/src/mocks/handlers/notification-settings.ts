import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { antiforgeryFailure, currentUser, nextId, unauthenticated } from './auth'
import { notificationsDb } from './notifications'
import { problem } from './problem'
import { record } from './projects'

type RuleEvent = Schemas['NotificationRuleEvent']
type RuleGroup = Schemas['NotificationRuleGroup']
type Email = Schemas['EmailDelivery']
interface Choice {
  inApp: boolean
  email: Email
}
type Channel = Schemas['PersonalNotificationChannelDto']

/**
 * FR-591, SPEC §4.142: the catalog as the backend's `NotificationRuleCatalog.All` (group, default, locked, actionable),
 * in display order. The page renders whatever the API sends, so tests may also replace `groups` wholesale.
 */
const catalog: { event: RuleEvent; group: RuleGroup; email: Email; locked?: boolean; actionable?: boolean }[] = [
  { event: 'gate_required', group: 'waiting_for_you', email: 'now', actionable: true },
  { event: 'gate_reminder', group: 'waiting_for_you', email: 'now', actionable: true },
  { event: 'gate_overdue', group: 'waiting_for_you', email: 'now', actionable: true },
  { event: 'artifact_ready', group: 'waiting_for_you', email: 'now' },
  { event: 'stack_profile_ready', group: 'waiting_for_you', email: 'now' },
  { event: 'release_awaiting_merge', group: 'waiting_for_you', email: 'now', actionable: true },
  { event: 'input_required', group: 'waiting_for_you', email: 'now', actionable: true },
  { event: 'budget_exceeded', group: 'waiting_for_you', email: 'now' },
  { event: 'tool_approval', group: 'waiting_for_you', email: 'now', actionable: true },
  { event: 'run_failed', group: 'runs', email: 'now' },
  { event: 'tracker_import_failed', group: 'runs', email: 'now' },
  { event: 'step_blocked', group: 'runs', email: 'now' },
  { event: 'run_finished', group: 'runs', email: 'digest' },
  { event: 'run_paused_reminder', group: 'runs', email: 'digest' },
  { event: 'review_completed', group: 'runs', email: 'digest' },
  { event: 'release_completed', group: 'releases_and_deployments', email: 'digest' },
  { event: 'release_failed', group: 'releases_and_deployments', email: 'now' },
  { event: 'rollback', group: 'releases_and_deployments', email: 'now' },
  { event: 'deployment_failed', group: 'releases_and_deployments', email: 'now' },
  { event: 'preview_ready', group: 'releases_and_deployments', email: 'digest' },
  { event: 'database_provisioning_failed', group: 'releases_and_deployments', email: 'now' },
  { event: 'database_expiring', group: 'releases_and_deployments', email: 'now' },
  { event: 'migration_failed', group: 'releases_and_deployments', email: 'now' },
  { event: 'deployment_target_attention', group: 'releases_and_deployments', email: 'now' },
  { event: 'connection_invalid', group: 'connections_and_account', email: 'now' },
  { event: 'llm_binding_cleared', group: 'connections_and_account', email: 'now' },
  { event: 'git_binding_cleared', group: 'connections_and_account', email: 'now' },
  { event: 'model_retiring', group: 'connections_and_account', email: 'now' },
  { event: 'contract_version_published', group: 'connections_and_account', email: 'now' },
  { event: 'report_outcome', group: 'connections_and_account', email: 'now' },
  { event: 'password_changed', group: 'security', email: 'now', locked: true },
  { event: 'app_connected', group: 'security', email: 'now', locked: true },
  { event: 'registration_changed', group: 'security', email: 'now', locked: true },
]

export const MAX_PERSONAL_CHANNELS = 5

interface StoredChannel extends Channel {
  userId: string
  /** The plain secret, kept so tests can check what was sent (the real API stores it encrypted). */
  secret: string | null
}

/** In-memory backend of Settings → Notifications (reset after each test by src/test/setup.ts). */
export const notificationSettingsDb = {
  /** Stored choices per user (only those that differ from the default, as the server keeps them). */
  rules: new Map<string, Map<RuleEvent, Choice>>(),
  emailStatus: 'ready' as Schemas['NotificationEmailStatus'],
  digestHour: 8,
  channels: [] as StoredChannel[],
  /** What the next test send answers. */
  testResult: { sent: true, error: null } as Schemas['PersonalNotificationChannelTestDto'],
  tests: 0,
}

export function resetNotificationSettingsDb() {
  notificationSettingsDb.rules = new Map()
  notificationSettingsDb.emailStatus = 'ready'
  notificationSettingsDb.digestHour = 8
  notificationSettingsDb.channels = []
  notificationSettingsDb.testResult = { sent: true, error: null }
  notificationSettingsDb.tests = 0
}

const masked = (url: string) => {
  try {
    return `${new URL(url).host}/…`
  } catch {
    return '…'
  }
}

/** Seeds a personal channel for the signed-in user. Slack and Teams take the URL as `secret` and show it masked. */
export function seedPersonalChannel(
  overrides: Partial<Omit<StoredChannel, 'id' | 'userId'>> & { url?: string } = {},
): StoredChannel {
  const { url, ...rest } = overrides
  const type = rest.type ?? 'email'
  const secretUrl = type === 'slack' || type === 'teams'
  const channel: StoredChannel = {
    id: nextId(),
    userId: currentUser()?.id ?? '',
    type,
    target: secretUrl ? masked(url ?? 'https://hooks.slack.com/services/T0/B0/x') : 'sam@example.com',
    hasSecret: secretUrl || type === 'webhook',
    secret: secretUrl ? (url ?? 'https://hooks.slack.com/services/T0/B0/x') : type === 'webhook' ? 'signing-key' : null,
    events: ['gate_required'],
    createdAt: '2026-12-01T10:00:00Z',
    ...rest,
  }
  notificationSettingsDb.channels.push(channel)
  return channel
}

function choicesOf(userId: string): Map<RuleEvent, Choice> {
  const stored = notificationSettingsDb.rules.get(userId)
  if (stored) {
    return stored
  }
  // §4.142: "Choices a user muted in 1.0.0 become off in every channel for that event."
  const muted = notificationsDb.muted.get(userId) ?? []
  return new Map<RuleEvent, Choice>(muted.map((t) => [t, { inApp: false, email: 'off' }]))
}

export function rulesDto(userId: string): Schemas['NotificationRulesDto'] {
  const choices = choicesOf(userId)
  const groups: Schemas['NotificationRuleGroupDto'][] = []
  for (const row of catalog) {
    let group = groups.find((g) => g.group === row.group)
    if (!group) {
      group = { group: row.group, events: [] }
      groups.push(group)
    }
    const choice = choices.get(row.event) ?? { inApp: true, email: row.email }
    group.events.push({
      event: row.event,
      inApp: choice.inApp,
      email: choice.email,
      defaultInApp: true,
      defaultEmail: row.email,
      locked: row.locked === true,
      actionable: row.actionable === true,
      requiredRole: row.actionable ? 'owner' : null,
    })
  }
  return {
    groups,
    emailStatus: notificationSettingsDb.emailStatus,
    digestHour: notificationSettingsDb.digestHour,
    maxPersonalChannels: MAX_PERSONAL_CHANNELS,
  }
}

const HTTPS = /^https:\/\/\S+$/

/** The address checks of the server (`PersonalChannelRules.ValidateAddress`), with its field names. */
function addressErrors(type: Channel['type'], target: string | null | undefined, secret: string | null | undefined, hasSaved: boolean) {
  const errors: Record<string, string[]> = {}
  if (type === 'slack' || type === 'teams') {
    if (secret == null ? !hasSaved : !HTTPS.test(secret)) {
      errors.secret = ['Use an https incoming-webhook URL.']
    }
  } else if (type === 'email') {
    if (!target?.includes('@')) {
      errors.target = ['Enter a valid email address.']
    }
  } else {
    if (!target || !HTTPS.test(target)) {
      errors.target = ['The webhook URL must use https.']
    }
    if (secret == null ? !hasSaved : !secret) {
      errors.secret = ['A webhook needs a signing secret.']
    }
  }
  return errors
}

const toDto = (c: StoredChannel): Channel => ({
  id: c.id,
  type: c.type,
  target: c.target,
  hasSecret: c.hasSecret,
  events: c.events,
  createdAt: c.createdAt,
})

function ownChannel(id: unknown) {
  const user = currentUser()
  return notificationSettingsDb.channels.find((c) => c.id === id && c.userId === user?.id)
}

export const notificationSettingsHandlers = [
  http.get('*/api/me/notification-rules', () => {
    const user = currentUser()
    return user ? HttpResponse.json<Schemas['NotificationRulesDto']>(rulesDto(user.id)) : unauthenticated()
  }),

  http.put('*/api/me/notification-rules', async ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const body = (await record(request)) as Schemas['UpdateNotificationRulesRequest'] | null
    const errors: Record<string, string[]> = {}
    const stored = new Map<RuleEvent, Choice>()
    ;(body?.rules ?? []).forEach((rule, i) => {
      const row = catalog.find((c) => c.event === rule.event)
      if (!row) {
        errors[`rules[${String(i)}]`] = ['Unknown event or email choice.']
      } else if (row.locked && (!rule.inApp || rule.email !== row.email)) {
        errors[`rules[${String(i)}].event`] = ['Security notices are always on, in app and by email.']
      } else if (!rule.inApp && rule.email === 'digest') {
        errors[`rules[${String(i)}].email`] = ['The digest lists in-app notices: turn the in-app notice on, or choose now or off.']
      } else if (!rule.inApp || rule.email !== row.email) {
        stored.set(rule.event, { inApp: rule.inApp, email: rule.email })
      }
    })
    if (Object.keys(errors).length > 0) {
      return problem(400, 'VALIDATION', 'The notification rules are invalid.', { errors })
    }
    notificationSettingsDb.rules.set(user.id, stored)
    return HttpResponse.json<Schemas['NotificationRulesDto']>(rulesDto(user.id))
  }),

  http.get('*/api/me/notification-channels', () => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    return HttpResponse.json<Schemas['PersonalNotificationChannelsDto']>({
      channels: notificationSettingsDb.channels.filter((c) => c.userId === user.id).map(toDto),
      maxChannels: MAX_PERSONAL_CHANNELS,
    })
  }),

  http.post('*/api/me/notification-channels', async ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const body = (await record(request)) as Schemas['CreatePersonalNotificationChannelRequest']
    const errors = addressErrors(body.type, body.target, body.secret, false)
    if (Object.keys(errors).length > 0) {
      return problem(400, 'VALIDATION', 'The channel is invalid.', { errors })
    }
    if (notificationSettingsDb.channels.filter((c) => c.userId === user.id).length >= MAX_PERSONAL_CHANNELS) {
      return problem(409, 'LIMIT_EXCEEDED', `You can have at most ${String(MAX_PERSONAL_CHANNELS)} personal channels. Remove one first.`)
    }
    const secretUrl = body.type === 'slack' || body.type === 'teams'
    const channel = seedPersonalChannel({
      type: body.type,
      target: secretUrl ? masked(body.secret ?? '') : (body.target ?? ''),
      hasSecret: Boolean(body.secret),
      secret: body.secret ?? null,
      events: body.events,
      createdAt: new Date().toISOString(),
    })
    return HttpResponse.json<Channel>(toDto(channel), { status: 201 })
  }),

  http.patch('*/api/me/notification-channels/:id', async ({ request, params }) => {
    if (!currentUser()) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const body = (await record(request)) as Schemas['UpdatePersonalNotificationChannelRequest']
    const channel = ownChannel(params.id)
    if (!channel) {
      return problem(404, 'NOT_FOUND', 'The channel was not found.')
    }
    const secretUrl = channel.type === 'slack' || channel.type === 'teams'
    const target = secretUrl ? null : (body.target ?? channel.target)
    const errors = addressErrors(channel.type, target, body.secret, channel.hasSecret)
    if (Object.keys(errors).length > 0) {
      return problem(400, 'VALIDATION', 'The channel is invalid.', { errors })
    }
    if (body.secret != null) {
      channel.secret = body.secret
      channel.hasSecret = true
      if (secretUrl) {
        channel.target = masked(body.secret)
      }
    }
    if (!secretUrl && target != null) {
      channel.target = target
    }
    if (body.events) {
      channel.events = body.events
    }
    return HttpResponse.json<Channel>(toDto(channel))
  }),

  http.delete('*/api/me/notification-channels/:id', async ({ request, params }) => {
    if (!currentUser()) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    await record(request)
    const channel = ownChannel(params.id)
    if (!channel) {
      return problem(404, 'NOT_FOUND', 'The channel was not found.')
    }
    notificationSettingsDb.channels = notificationSettingsDb.channels.filter((c) => c !== channel)
    return new HttpResponse(null, { status: 204 })
  }),

  http.post('*/api/me/notification-channels/:id/test', async ({ request, params }) => {
    if (!currentUser()) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    await record(request)
    if (!ownChannel(params.id)) {
      return problem(404, 'NOT_FOUND', 'The channel was not found.')
    }
    notificationSettingsDb.tests += 1
    if (notificationSettingsDb.tests > 5) {
      return problem(429, 'RATE_LIMITED', 'Too many test messages.', { headers: { 'Retry-After': '30' } })
    }
    return HttpResponse.json<Schemas['PersonalNotificationChannelTestDto']>(notificationSettingsDb.testResult)
  }),
]
