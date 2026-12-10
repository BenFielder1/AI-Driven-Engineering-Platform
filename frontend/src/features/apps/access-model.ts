import type { BadgeTone } from '../../components/ui/badge'
import type { AppGrantState, AppPackSecret } from './access-api'
import { shellQuote } from './app-rules'

/** The environment variable the start-run request reads the access token from (the token request's `access_token`). */
export const ACCESS_TOKEN_ENV_VAR = 'TEVRIN_ACCESS_TOKEN'

/** FR-486: an app holds at most 50 active grants. */
export const GRANTS_MAX = 50

/** SPEC §7: the empty state of /apps/{id}/access. */
export const ACCESS_EMPTY_COPY = 'This app can’t use any workflows yet'

/** §4.109: a grant's state as a label, a tone, and what it means for the app. */
export const grantStateCopy: Record<AppGrantState, { label: string; tone: BadgeTone; text: string }> = {
  active: { label: 'Active', tone: 'success', text: 'The app can get tokens for this workflow and start runs.' },
  removed: { label: 'Removed', tone: 'neutral', text: 'You removed this access. Request it again to use the workflow.' },
  blocked: { label: 'Blocked', tone: 'danger', text: 'The publisher has blocked this app. It can’t request this workflow.' },
  revoked: {
    label: 'Revoked',
    tone: 'warning',
    text: 'Access ended because the workflow was withdrawn or is no longer shared with you. Request it again if it is available.',
  },
}

/** §4.109: the states the app's owner may request access from (none, removed, revoked). Blocked is the publisher's. */
export const canRequestAgain = (state: AppGrantState) => state === 'removed' || state === 'revoked'

/** FR-523: the hosts the latest version sends a secret to that its stored value isn't confirmed for (needs confirming). */
export function newHosts(secret: AppPackSecret): string[] {
  const confirmed = new Set(secret.confirmedHosts)
  return secret.hosts.filter((h) => !confirmed.has(h))
}

/** FR-523, FR-524: a secret that refuses a run's start until the owner acts: a `consumer` one not set, or any needing confirming. */
export const blocksRuns = (secret: AppPackSecret) =>
  secret.state === 'needs_confirming' || (secret.state === 'not_set' && secret.providedBy === 'consumer')

/** FR-523: a secret's state as a label (the last 4 characters when set). */
export function secretStateLabel(secret: AppPackSecret): string {
  if (secret.state === 'set') {
    return secret.last4 ? `Set (…${secret.last4})` : 'Set'
  }
  return secret.state === 'needs_confirming' ? 'Needs confirming' : 'Not set'
}

export const secretStateTones: Record<AppPackSecret['state'], BadgeTone> = { not_set: 'neutral', set: 'success', needs_confirming: 'warning' }

/** ConsumerSecretRules.ValueProblem: 8–4,000 printable ASCII characters (the value is sent in a request header). */
export const SECRET_VALUE_MIN = 8
export const SECRET_VALUE_MAX = 4000

export function secretValueProblem(value: string): string | null {
  if (value.trim() === '') {
    return 'Enter the value.'
  }
  if (value.length < SECRET_VALUE_MIN) {
    return `Use at least ${String(SECRET_VALUE_MIN)} characters.`
  }
  if (value.length > SECRET_VALUE_MAX) {
    return `Use at most ${String(SECRET_VALUE_MAX)} characters.`
  }
  // Printable ASCII only: space to tilde.
  return /^[\x20-\x7e]*$/.test(value) ? null : 'Use only ASCII letters, digits and symbols, with no line breaks: it is sent in a request header.'
}

type Json = null | boolean | number | string | Json[] | { [key: string]: Json }

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

/** `v` as a list of unknowns (empty when it isn't an array). */
const asArray = (v: unknown): unknown[] => (Array.isArray(v) ? (v as unknown[]) : [])

/**
 * A placeholder value shaped by a JSON Schema, for the start-run example: an object gets its required properties (or
 * all, when none is required), each with a placeholder of its type. Bounded in depth; anything unknown is `null`.
 */
export function placeholderFromSchema(schema: unknown, depth = 0): Json {
  if (!isRecord(schema) || depth > 4) {
    return null
  }
  if ('example' in schema) {
    return (schema.example ?? null) as Json
  }
  const examples = asArray(schema.examples)
  if (examples.length > 0) {
    return (examples[0] ?? null) as Json
  }
  const choices = asArray(schema.enum)
  if (choices.length > 0) {
    return (choices[0] ?? null) as Json
  }
  const type = Array.isArray(schema.type) ? asArray(schema.type).find((t) => t !== 'null') : schema.type
  switch (type) {
    case 'string':
      return ''
    case 'integer':
    case 'number':
      return 0
    case 'boolean':
      return false
    case 'array':
      return []
    case 'object':
    case undefined: {
      const properties = isRecord(schema.properties) ? schema.properties : {}
      const required = asArray(schema.required).filter((k): k is string => typeof k === 'string')
      const keys = required.length > 0 ? required : Object.keys(properties)
      if (type === undefined && keys.length === 0) {
        // No type and nothing to go on: an empty object for a whole input, else null to fill in.
        return depth === 0 ? {} : null
      }
      return Object.fromEntries(keys.map((k) => [k, placeholderFromSchema(properties[k] ?? {}, depth + 1)]))
    }
    default:
      return null
  }
}

export interface StartRunPipeline {
  /** The public name, `<slug>.<key>` (D-1.0.0-60). */
  id: string
  inputs: readonly { key: string; format: 'json' | 'markdown'; schema?: unknown }[]
}

/** FR-492: the body of a start-run request: the pipeline and a placeholder per input (from its schema). */
export function startRunBody(pipeline: StartRunPipeline | undefined): Record<string, Json> {
  if (!pipeline) {
    return {}
  }
  const body: Record<string, Json> = { pipeline: pipeline.id }
  if (pipeline.inputs.length > 0) {
    body.inputs = Object.fromEntries(
      pipeline.inputs.map((i) => [i.key, i.format === 'markdown' ? '' : (placeholderFromSchema(i.schema ?? null) ?? {})]),
    )
  }
  return body
}

/** The consumer API's base URL without a trailing slash. */
const trimBase = (base: string) => base.replace(/\/+$/, '')

/**
 * FR-485, FR-492: a ready-to-run start-run request against the consumer API. The access token comes from
 * `$TEVRIN_ACCESS_TOKEN`, so the snippet never contains a token or a secret.
 */
export function startRunSnippet(consumerApiBaseUrl: string, slug: string, pipeline: StartRunPipeline | undefined): string {
  return [
    `curl -X POST ${shellQuote(`${trimBase(consumerApiBaseUrl)}/v1/workflows/${encodeURIComponent(slug)}/runs`)} \\`,
    `  --header "Authorization: Bearer $${ACCESS_TOKEN_ENV_VAR}" \\`,
    `  --header 'Content-Type: application/json' \\`,
    `  --data ${shellQuote(JSON.stringify(startRunBody(pipeline), null, 2))}`,
  ].join('\n')
}
