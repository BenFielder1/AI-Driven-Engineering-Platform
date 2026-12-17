import { z } from 'zod'

import type { Schemas } from '../../../api/client'
import { channelTypeLabels } from '../labels'
import { limits } from '../schemas'

type ChannelType = Schemas['NotificationChannelType']

/** Slack and Teams incoming-webhook URLs are bearer credentials, so they're sent and stored as the channel secret. */
export const urlIsSecret = (type: ChannelType) => type === 'slack' || type === 'teams'

const HTTPS_URL = /^https:\/\/\S+$/

/** A channel's address as a form holds it. `entering` is true when a secret must be typed (none saved, or replacing it). */
export interface ChannelAddress {
  type: ChannelType
  target: string
  secret: string
  entering: boolean
}

export interface ChannelAddressIssue {
  path: 'target' | 'secret'
  message: string
}

/**
 * The address and secret checks of a notification channel (FR-47, FR-592: personal channels follow the same rules as
 * project channels). The server checks again; this is the copy the forms show first.
 */
export function channelAddressIssues(c: ChannelAddress): ChannelAddressIssue[] {
  const issues: ChannelAddressIssue[] = []
  const add = (path: ChannelAddressIssue['path'], message: string) => {
    issues.push({ path, message })
  }
  if (urlIsSecret(c.type)) {
    const label = channelTypeLabels[c.type]
    const url = c.secret.trim()
    if (c.entering && !url) {
      add('secret', `Enter the ${label} incoming-webhook URL.`)
    } else if (c.entering && !HTTPS_URL.test(url)) {
      add('secret', `Use the https:// incoming-webhook URL from ${label}.`)
    } else if (url.length > limits.urlMax) {
      add('secret', `The URL is at most ${String(limits.urlMax)} characters.`)
    }
    return issues
  }
  const target = c.target.trim()
  if (!target) {
    add('target', c.type === 'email' ? 'Enter an email address.' : 'Enter the webhook URL.')
  } else if (c.type === 'email' && !z.email().safeParse(target).success) {
    add('target', 'Enter a valid email address.')
  } else if (c.type === 'webhook' && !HTTPS_URL.test(target)) {
    add('target', 'Enter an https:// URL.')
  } else if (target.length > limits.urlMax) {
    add('target', `The target is at most ${String(limits.urlMax)} characters.`)
  }
  // FR-47, NFR-SEC: webhook bodies are always HMAC-signed, so a key is required unless one is saved and kept.
  if (c.type === 'webhook' && c.entering && !c.secret.trim()) {
    add('secret', 'Enter a signing key: webhook bodies are always HMAC-signed.')
  } else if (c.type === 'webhook' && c.secret.length > limits.secretMax) {
    add('secret', `The signing key is at most ${String(limits.secretMax)} characters.`)
  }
  return issues
}

/** The hint under a Slack or Teams URL field. */
export const webhookUrlHint = (type: ChannelType) =>
  `The incoming-webhook URL from ${channelTypeLabels[type]}. It works like a password, so it's stored encrypted and only its host is shown again.`

/** The hint under a webhook's signing key. */
export const signingKeyHint =
  "HMAC key used to sign each webhook body so the receiver can verify it came from Tevrin. Stored encrypted; it's never shown again."
