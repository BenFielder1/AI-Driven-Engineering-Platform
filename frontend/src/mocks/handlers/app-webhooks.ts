import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { appsDb, ownApp } from './apps'
import { antiforgeryFailure, currentUser, nextId, unauthenticated } from './auth'
import { problem } from './problem'

type AppWebhookDto = Schemas['AppWebhookDto']
type AppWebhookDeliveryDto = Schemas['AppWebhookDeliveryDto']

/** A stored app webhook (FR-498): the DTO plus its app and current secret (returned only on create and rotate). */
export interface StoredAppWebhook extends AppWebhookDto {
  appId: string
  secret: string
}

/** A stored delivery (§4.114): the DTO plus its webhook. */
export interface StoredAppWebhookDelivery extends AppWebhookDeliveryDto {
  webhookId: string
}

/** §4.114's events, in its order (AppWebhookEvents.All). */
const events: readonly string[] = [
  'run.started', 'run.completed', 'run.failed', 'run.cancelled', 'run.vetoed', 'gate.pending', 'gate.decided', 'input.required',
]

let secretCounter = 0
const newSecret = () => {
  secretCounter += 1
  return `whsec_${String(secretCounter).padStart(40, 'B')}`
}

/** Seeds a webhook on `appId` (default: active, `run.completed`, no failures). */
export function seedAppWebhook(appId: string, overrides: Partial<StoredAppWebhook> = {}): StoredAppWebhook {
  const webhook: StoredAppWebhook = {
    id: nextId(),
    appId,
    url: `https://hooks.example.com/tevrin/${String(appsDb.webhooks.length + 1)}`,
    events: ['run.completed'],
    paused: false,
    failureStreak: 0,
    createdAt: '2026-12-07T09:00:00Z',
    previousSecretExpiresAt: null,
    secret: newSecret(),
    ...overrides,
  }
  appsDb.webhooks.push(webhook)
  return webhook
}

/** Seeds a delivery of `webhook` (default: a delivered `run.completed`). */
export function seedAppWebhookDelivery(webhook: StoredAppWebhook, overrides: Partial<AppWebhookDeliveryDto> = {}): StoredAppWebhookDelivery {
  const delivery: StoredAppWebhookDelivery = {
    id: nextId(),
    webhookId: webhook.id,
    eventType: 'run.completed',
    runId: nextId(),
    gateId: null,
    status: 'delivered',
    attempts: 1,
    nextAttemptAt: null,
    lastStatusCode: 200,
    lastError: null,
    createdAt: new Date(Date.parse('2026-12-07T09:00:00Z') + appsDb.webhookDeliveries.length * 60_000).toISOString(),
    deliveredAt: '2026-12-07T09:00:01Z',
    ...overrides,
  }
  appsDb.webhookDeliveries.push(delivery)
  return delivery
}

// eslint-disable-next-line @typescript-eslint/no-unused-vars
const toDto = ({ appId, secret, ...w }: StoredAppWebhook): AppWebhookDto => w
// eslint-disable-next-line @typescript-eslint/no-unused-vars
const toDeliveryDto = ({ webhookId, ...d }: StoredAppWebhookDelivery): AppWebhookDeliveryDto => d

const notFound = () => problem(404, 'NOT_FOUND', 'The webhook was not found.')
const browserSessionOnly = () => (appsDb.viaPat ? problem(403, 'FORBIDDEN', "You don't have permission to do that.") : null)

/** AppWebhookRules.Validate, as far as a mock needs: https on 443, no user info or fragment, one or more known events. */
function validate(url: string | null | undefined, chosen: string[] | null | undefined, partial: boolean): Response | null {
  const errors: Record<string, string[]> = {}
  if (!partial || url != null) {
    const u = url?.trim() ?? ''
    if (!/^https:\/\/[^/?#@:\s]+(:443)?([/?][^#\s]*)?$/i.test(u)) errors.url = ['Use an https:// URL on port 443.']
    else if (/^https:\/\/(localhost|127\.|10\.|192\.168\.)/i.test(u)) errors.url = ['The host must be a public address.']
  }
  if (!partial || chosen != null) {
    if (!chosen || chosen.length === 0) errors.events = ['Choose at least one event.']
    else if (chosen.some((e) => !events.includes(e))) errors.events = ['Unknown event.']
  }
  return Object.keys(errors).length > 0 ? problem(400, 'VALIDATION', 'The webhook is invalid.', { errors }) : null
}

const ordered = (chosen: string[]) => events.filter((e) => chosen.includes(e))

function guard(request: Request | null, appId: unknown): Response | { appId: string } {
  if (!currentUser()) return unauthenticated()
  if (request) {
    const refused = antiforgeryFailure(request)
    if (refused) return refused
  }
  const app = ownApp(appId)
  return app instanceof Response ? app : { appId: app.id }
}

const findHook = (appId: string, id: unknown) => appsDb.webhooks.find((w) => w.appId === appId && w.id === id)

/** 1.0.0 M104 (FR-498, §4.114, D-1.0.0-64): `/api/apps/{appId}/webhooks…` as AppWebhookEndpoints answers it (owner only). */
export const appWebhookHandlers = [
  http.get('*/api/apps/:appId/webhooks', ({ params }) => {
    const g = guard(null, params.appId)
    if (g instanceof Response) return g
    return HttpResponse.json<AppWebhookDto[]>(appsDb.webhooks.filter((w) => w.appId === g.appId).map(toDto))
  }),

  http.post('*/api/apps/:appId/webhooks', async ({ request, params }) => {
    const g = guard(request, params.appId)
    if (g instanceof Response) return g
    const refused = browserSessionOnly()
    if (refused) return refused
    const body = (await request.json()) as Schemas['CreateAppWebhookRequest']
    const invalid = validate(body.url, body.events, false)
    if (invalid) return invalid
    if (appsDb.webhooks.filter((w) => w.appId === g.appId).length >= 5) {
      return problem(409, 'LIMIT_EXCEEDED', 'An app can have at most 5 webhooks.', { reason: 'webhooks' })
    }
    const stored = seedAppWebhook(g.appId, { url: body.url?.trim() ?? '', events: ordered(body.events ?? []), createdAt: new Date().toISOString() })
    return HttpResponse.json<Schemas['AppWebhookWithSecretDto']>({ webhook: toDto(stored), secret: stored.secret }, { status: 201 })
  }),

  http.get('*/api/apps/:appId/webhooks/:webhookId', ({ params }) => {
    const g = guard(null, params.appId)
    if (g instanceof Response) return g
    const hook = findHook(g.appId, params.webhookId)
    return hook ? HttpResponse.json<AppWebhookDto>(toDto(hook)) : notFound()
  }),

  http.patch('*/api/apps/:appId/webhooks/:webhookId', async ({ request, params }) => {
    const g = guard(request, params.appId)
    if (g instanceof Response) return g
    const hook = findHook(g.appId, params.webhookId)
    if (!hook) return notFound()
    const body = (await request.json()) as Schemas['UpdateAppWebhookRequest']
    const invalid = validate(body.url, body.events, true)
    if (invalid) return invalid
    if (body.url != null) hook.url = body.url.trim()
    if (body.events != null) hook.events = ordered(body.events)
    if (body.paused != null) {
      hook.paused = body.paused
      if (!body.paused) hook.failureStreak = 0
    }
    return HttpResponse.json<AppWebhookDto>(toDto(hook))
  }),

  http.delete('*/api/apps/:appId/webhooks/:webhookId', ({ request, params }) => {
    const g = guard(request, params.appId)
    if (g instanceof Response) return g
    const hook = findHook(g.appId, params.webhookId)
    if (!hook) return notFound()
    appsDb.webhooks = appsDb.webhooks.filter((w) => w.id !== hook.id)
    appsDb.webhookDeliveries = appsDb.webhookDeliveries.filter((d) => d.webhookId !== hook.id)
    return new HttpResponse(null, { status: 204 })
  }),

  http.get('*/api/apps/:appId/webhooks/:webhookId/deliveries', ({ request, params }) => {
    const g = guard(null, params.appId)
    if (g instanceof Response) return g
    const hook = findHook(g.appId, params.webhookId)
    if (!hook) return notFound()
    const q = new URL(request.url).searchParams
    appsDb.deliveryQueries.push(Object.fromEntries(q))
    const limit = q.get('limit') === null ? 50 : Number(q.get('limit'))
    if (!Number.isInteger(limit) || limit < 1 || limit > 200) {
      return problem(400, 'VALIDATION', 'Invalid.', { errors: { limit: ['limit must be between 1 and 200.'] } })
    }
    const all = appsDb.webhookDeliveries.filter((d) => d.webhookId === hook.id).sort((x, y) => y.createdAt.localeCompare(x.createdAt))
    const cursor = q.get('cursor')
    const start = cursor === null ? 0 : all.findIndex((d) => d.id === cursor) + 1
    const items = all.slice(start, start + limit)
    const more = start + limit < all.length
    return HttpResponse.json<Schemas['AppWebhookDeliveryListDto']>({ items: items.map(toDeliveryDto), nextCursor: more ? (items.at(-1)?.id ?? null) : null })
  }),

  // D-1.0.0-64: 409 CONFLICT while paused; 429 RATE_LIMITED while a ping from the last minute is pending.
  http.post('*/api/apps/:appId/webhooks/:webhookId/test', ({ request, params }) => {
    const g = guard(request, params.appId)
    if (g instanceof Response) return g
    const hook = findHook(g.appId, params.webhookId)
    if (!hook) return notFound()
    if (hook.paused) return problem(409, 'CONFLICT', 'The webhook is paused. Resume it to send a test delivery.')
    const recent = appsDb.webhookDeliveries.some(
      (d) => d.webhookId === hook.id && d.eventType === 'ping' && d.status === 'pending' && Date.now() - Date.parse(d.createdAt) < 60_000,
    )
    if (recent) return problem(429, 'RATE_LIMITED', 'A test delivery is already on its way. Try again in a minute.', { headers: { 'Retry-After': '45' } })
    const ping = seedAppWebhookDelivery(hook, {
      eventType: 'ping', runId: null, status: 'pending', attempts: 0, lastStatusCode: null, deliveredAt: null, createdAt: new Date().toISOString(),
    })
    return HttpResponse.json<AppWebhookDeliveryDto>(toDeliveryDto(ping), { status: 202 })
  }),

  http.post('*/api/apps/:appId/webhooks/:webhookId/rotate', ({ request, params }) => {
    const g = guard(request, params.appId)
    if (g instanceof Response) return g
    const refused = browserSessionOnly()
    if (refused) return refused
    const hook = findHook(g.appId, params.webhookId)
    if (!hook) return notFound()
    hook.secret = newSecret()
    hook.previousSecretExpiresAt = new Date(Date.now() + 24 * 3600_000).toISOString()
    return HttpResponse.json<Schemas['AppWebhookWithSecretDto']>({ webhook: toDto(hook), secret: hook.secret })
  }),
]
