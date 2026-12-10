import type { StatusTone } from '../../components/shared/status-badge'
import { docsUrl } from '../marketing/content/site-nav'
import type { AppWebhook, AppWebhookDeliveryStatus } from './webhooks-api'

/** FR-498: an app has at most 5 webhooks (AppWebhookRules.MaxPerApp). */
export const APP_WEBHOOK_LIMIT = 5

/** §4.107, HttpToolRules: a webhook URL is at most 2,000 characters. */
export const APP_WEBHOOK_URL_MAX = 2000

/** §4.114's events, in its order, with what each means (CreateAppWebhookRequest; the schema types them as strings). */
export const APP_WEBHOOK_EVENTS = [
  { value: 'run.started', label: 'A run started' },
  { value: 'run.completed', label: 'A run completed' },
  { value: 'run.failed', label: 'A run failed' },
  { value: 'run.cancelled', label: 'A run was cancelled' },
  { value: 'run.vetoed', label: 'A run was vetoed' },
  { value: 'gate.pending', label: 'A gate is waiting for a decision' },
  { value: 'gate.decided', label: 'A gate was approved or rejected' },
  { value: 'input.required', label: 'A run needs input' },
] as const

export type AppWebhookEvent = (typeof APP_WEBHOOK_EVENTS)[number]['value']

/** The integration guide's signature section (FR-498, §4.114). */
export const WEBHOOK_SIGNATURE_DOCS = docsUrl('guides/integrate-a-workflow/#verify-the-signature')

/** The events in §4.114's order without repeats (as the API stores them). */
export function orderedEvents(events: Iterable<string>): string[] {
  const chosen = new Set(events)
  return APP_WEBHOOK_EVENTS.map((e) => e.value).filter((e) => chosen.has(e))
}

/**
 * FR-498, §4.107: the URL's problem, if any, checked as AppWebhookRules.CheckUrl does before sending: an `https://` URL
 * of at most 2,000 characters, no spaces, placeholders, user name or password, or fragment, and port 443 only. Whether
 * the host is public is the API's call (it answers 400 VALIDATION with the reason).
 */
export function webhookUrlProblem(value: string): string | null {
  const url = value.trim()
  if (url === '') {
    return 'Enter the URL your software receives deliveries at.'
  }
  if (url.length > APP_WEBHOOK_URL_MAX) {
    return `Use at most ${String(APP_WEBHOOK_URL_MAX)} characters.`
  }
  if (!/^https:\/\//i.test(url)) {
    return 'Use an https:// URL.'
  }
  if (/[\s\p{Cc}]/u.test(url)) {
    return "A URL can't contain spaces or control characters."
  }
  if (url.includes('{') || url.includes('}')) {
    return "A webhook URL can't contain placeholders."
  }
  const rest = url.slice(8)
  const end = rest.search(/[/?#]/)
  const authority = end < 0 ? rest : rest.slice(0, end)
  if (authority.includes('@')) {
    return "A URL can't contain a user name or password."
  }
  if (end >= 0 && rest.slice(end).includes('#')) {
    return "A URL can't have a fragment (#)."
  }
  const host = authority.startsWith('[') ? authority.slice(0, authority.indexOf(']') + 1) : authority.split(':')[0] ?? ''
  const port = authority.slice(host.length)
  if (host === '' || host === '[]') {
    return 'Enter the host, such as https://example.com/hooks/tevrin.'
  }
  if (port !== '' && port !== ':443') {
    return 'Only port 443 is allowed.'
  }
  return null
}

/** FR-498: at least one event. */
export function webhookEventsProblem(events: readonly string[]): string | null {
  return events.length === 0 ? 'Choose at least one event.' : null
}

/** A webhook's state for the list (FR-498, §4.114): paused ones say how many deliveries failed in a row. */
export function webhookState(webhook: AppWebhook): { label: string; tone: StatusTone } {
  if (webhook.paused) {
    return { label: 'Paused', tone: 'warning' }
  }
  return webhook.failureStreak > 0 ? { label: 'Active, failing', tone: 'destructive' } : { label: 'Active', tone: 'success' }
}

/** "3 failed deliveries in a row", or null when none failed. */
export function failureStreakCopy(streak: number): string | null {
  if (streak <= 0) {
    return null
  }
  return `${String(streak)} failed ${streak === 1 ? 'delivery' : 'deliveries'} in a row`
}

export const deliveryStatusLabels: Record<AppWebhookDeliveryStatus, string> = {
  pending: 'Pending',
  delivered: 'Delivered',
  failed: 'Failed',
}

export const deliveryStatusTones: Record<AppWebhookDeliveryStatus, StatusTone> = {
  pending: 'info',
  delivered: 'success',
  failed: 'destructive',
}
