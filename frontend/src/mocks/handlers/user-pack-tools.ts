import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { secretNamePattern, secretNamesIn } from '../../features/pack-builder/tools/tool-model'
import { problem } from './problem'
import { record } from './projects'
import { nextVersion, userPacksDb, type MockSecret, type StoredUserPack } from './user-pack-store'
import { packAccess, validation } from './user-packs'

/**
 * FR-455, FR-457 (1.0.0 M91): a user pack's secrets and the tool test, as UserPackToolEndpoints answers them. Viewers
 * list the secrets (last4 for Owners and admins only); only an Owner sets, describes or removes one. A secret's value is
 * never kept here: a set keeps its last 4 characters and drops the rest. The test runs for Contributors and up, at most
 * 10 a minute (the 11th is 429 RATE_LIMITED); a destructive tool needs `confirm`.
 */

const TEST_LIMIT = 10
const MAX_VALUE = 4_000

/** A line break or other control character (refused in a secret value). */
function hasControl(value: string): boolean {
  for (let i = 0; i < value.length; i++) {
    if (value.charCodeAt(i) < 32) {
      return true
    }
  }
  return false
}

/** Secret values are ASCII (they go into HTTP headers). */
function isAscii(value: string): boolean {
  for (let i = 0; i < value.length; i++) {
    if (value.charCodeAt(i) > 126) {
      return false
    }
  }
  return true
}

const isOwner = (level: string) => level === 'owner' || level === 'admin'

/** A tool URL's host (lower case), or '' when it has none. */
const hostOf = (url: string) => /^https:\/\/([^/?#:]+)/i.exec(url)?.[1]?.toLowerCase() ?? ''

/** Secret name → the tools whose headers name it, and the hosts those tools call, each sorted. */
function secretUsers(pack: StoredUserPack): Map<string, { tools: string[]; hosts: string[] }> {
  const users = new Map<string, { tools: string[]; hosts: string[] }>()
  for (const tool of pack.tools) {
    for (const name of secretNamesIn(Object.values(tool.headers))) {
      const entry = users.get(name) ?? { tools: [], hosts: [] }
      users.set(name, {
        tools: [...entry.tools, tool.key].sort(),
        hosts: [...new Set([...entry.hosts, hostOf(tool.url)])].filter((h) => h !== '').sort(),
      })
    }
  }
  return users
}

function secretDto(pack: StoredUserPack, s: MockSecret, owner: boolean): Schemas['PackSecretDto'] {
  const use = secretUsers(pack).get(s.name) ?? { tools: [], hosts: [] }
  return { ...s, last4: owner ? s.last4 : null, usedBy: use.tools, unconfirmedHosts: use.hosts.filter((h) => !s.confirmedHosts.includes(h)) }
}

/** FR-522: the data sources (fetch rules) whose `base` is `secret("name")`, sorted. */
function baseSecretUsers(pack: StoredUserPack, name: string): string[] {
  return pack.rules
    .filter((rule) => {
      const base = rule.type === 'fetch' && typeof rule.definition === 'object' && rule.definition !== null ? (rule.definition as { base?: unknown }).base : undefined
      return typeof base === 'string' && base.trim() === `secret("${name}")`
    })
    .map((rule) => rule.key)
    .sort()
}

const unsaved = (name: string): MockSecret => ({ name, description: null, providedBy: 'publisher', hasValue: false, last4: null, updatedAt: null, confirmedHosts: [] })

function secretList(pack: StoredUserPack, owner: boolean): Schemas['PackSecretDto'][] {
  const names = [...new Set([...pack.secrets.map((s) => s.name), ...secretUsers(pack).keys()])].sort()
  return names.map((name) => secretDto(pack, pack.secrets.find((s) => s.name === name) ?? unsaved(name), owner))
}

/** The pack of an Owner's write (403 for anyone else, as the endpoints' ChangeSettings check). */
function ownerPack(id: unknown, request: Request) {
  const r = packAccess(id, request, true)
  if (r instanceof Response) {
    return r
  }
  return isOwner(r.a.level) ? r : problem(403, 'FORBIDDEN', 'Only project Owners change pack secrets.')
}

/** The stored secret `name`, added (within the limit of 20) when it is new. */
function secretRow(pack: StoredUserPack, name: string, description: unknown): MockSecret | Response {
  if (!secretNamePattern.test(name)) {
    return validation({ name: ['A secret name is 1–64 letters, digits and underscores, starting with a letter or underscore.'] })
  }
  let row = pack.secrets.find((s) => s.name === name)
  if (!row) {
    if (pack.secrets.length >= 20) {
      return problem(409, 'LIMIT_EXCEEDED', 'The pack is at its limit of 20 secrets.', { reason: 'secrets' })
    }
    const added = unsaved(name)
    pack.secrets = [...pack.secrets, added].sort((x, y) => x.name.localeCompare(y.name))
    row = added
  }
  if (typeof description === 'string') {
    row.description = description.trim() === '' ? null : description.trim()
  }
  row.updatedAt = new Date().toISOString()
  pack.version = nextVersion()
  return row
}

/** §4.107 rule 6: credential headers and headers that use a secret are `[redacted]` in the recorded call. */
const redactHeaders = (headers: Record<string, string>) =>
  Object.fromEntries(
    Object.entries(headers).map(([k, v]) => [k, /authorization|token|key|secret/i.test(k) || v.includes('{{secret.') ? '[redacted]' : v]),
  )

const fillUrl = (url: string, args: Record<string, unknown>) =>
  url.replace(/\{([^{}]*)\}/g, (_, name: string) => encodeURIComponent(JSON.stringify(args[name] ?? '').replace(/^"|"$/g, '')))

export const userPackToolHandlers = [
  http.get('*/api/engine-projects/:id/pack/secrets', ({ request, params }) => {
    const r = packAccess(params.id, request, false)
    return r instanceof Response ? r : HttpResponse.json(secretList(r.pack, isOwner(r.a.level)))
  }),
  http.put('*/api/engine-projects/:id/pack/secrets/:name', async ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const body = (await record(request)) as Schemas['SetPackSecretRequest']
    const value = body.value ?? ''
    if (value.trim() === '') {
      return validation({ value: ['A value is required.'] })
    }
    if (value.length > MAX_VALUE || hasControl(value)) {
      return validation({ value: [value.length > MAX_VALUE ? 'Use at most 4000 characters.' : "A secret value can't contain line breaks or control characters."] })
    }
    if (!isAscii(value)) {
      return validation({ value: ['A secret value uses ASCII characters only.'] })
    }
    const row = secretRow(r.pack, String(params.name), body.description)
    if (row instanceof Response) {
      return row
    }
    row.hasValue = true
    row.last4 = value.slice(-4)
    // Setting a value confirms the hosts of the tools that use it now.
    const hosts = secretUsers(r.pack).get(row.name)?.hosts ?? []
    row.confirmedHosts = [...new Set([...row.confirmedHosts, ...hosts])].sort()
    return HttpResponse.json(secretDto(r.pack, row, true))
  }),
  http.patch('*/api/engine-projects/:id/pack/secrets/:name', async ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    const body = (await record(request)) as Schemas['UpdatePackSecretRequest']
    // FR-522: a data source's base secret (`base: secret("NAME")`) must stay the publisher's.
    if (body.providedBy && body.providedBy !== 'publisher') {
      const bases = baseSecretUsers(r.pack, String(params.name))
      if (bases.length > 0) {
        return problem(409, 'CONFLICT', `'${String(params.name)}' is the base URL of ${bases.join(', ')}, so only the publisher can provide it.`, { details: bases })
      }
    }
    const hosts = body.confirmedHosts
    if (hosts && (hosts.length > 20 || hosts.some((h) => !/^[a-z0-9.-]+$/i.test(h)))) {
      return validation({ confirmedHosts: [hosts.length > 20 ? 'Confirm at most 20 hosts.' : 'A host is a domain name, such as api.acme.test.'] })
    }
    const row = secretRow(r.pack, String(params.name), body.description)
    if (row instanceof Response) {
      return row
    }
    if (hosts) {
      row.confirmedHosts = [...new Set(hosts.map((h) => h.toLowerCase()))].sort()
    }
    if (body.providedBy) {
      row.providedBy = body.providedBy
    }
    return HttpResponse.json(secretDto(r.pack, row, true))
  }),
  http.delete('*/api/engine-projects/:id/pack/secrets/:name', ({ request, params }) => {
    const r = ownerPack(params.id, request)
    if (r instanceof Response) {
      return r
    }
    if (!r.pack.secrets.some((s) => s.name === params.name)) {
      return problem(404, 'NOT_FOUND', `The secret '${String(params.name)}' was not found in this pack.`)
    }
    r.pack.secrets = r.pack.secrets.filter((s) => s.name !== params.name)
    r.pack.version = nextVersion()
    return new HttpResponse(null, { status: 204 })
  }),
  http.post('*/api/engine-projects/:id/pack/tools/:key/test', async ({ request, params }) => {
    const r = packAccess(params.id, request, true)
    if (r instanceof Response) {
      return r
    }
    const tool = r.pack.tools.find((t) => t.key === params.key)
    if (!tool) {
      return problem(404, 'NOT_FOUND', 'The component was not found.')
    }
    if (userPacksDb.toolTests.filter((t) => t.projectId === r.a.project.id).length >= TEST_LIMIT) {
      return problem(429, 'RATE_LIMITED', 'Too many tool tests.', { headers: { 'Retry-After': '42' } })
    }
    const body = (await record(request)) as Schemas['TestPackToolRequest']
    userPacksDb.toolTests.push({ projectId: r.a.project.id, key: tool.key, body })
    if (tool.tier === 'destructive' && !body.confirm) {
      return validation({ confirm: ['This tool is destructive: confirm the test, which may change or delete data.'] })
    }
    const args = (body.arguments ?? {}) as Record<string, unknown>
    // §4.107 row 3: a host that resolves to a private address is blocked; no request is sent.
    if (tool.url.startsWith('https://internal.')) {
      return problem(400, 'TOOL_CALL_BLOCKED', 'The tool tried to call an address that is not allowed.')
    }
    const request_ = { method: tool.method, url: fillUrl(tool.url, args), headers: redactHeaders(tool.headers) }
    // A secret with no value, or not confirmed for the tool's host, is refused before any request (409 SECRET_REQUIRED).
    const host = hostOf(tool.url)
    const refused = tool.secretNames.find((n) => !r.pack.secrets.some((s) => s.name === n && s.hasValue && s.confirmedHosts.includes(host)))
    if (refused) {
      return problem(409, 'SECRET_REQUIRED', `The secret '${refused}' isn't set or isn't confirmed for ${host}.`)
    }
    const result: Schemas['PackToolTestResultDto'] = {
      status: 200,
      durationMs: 142,
      contentType: 'application/json',
      body: '{"id":"A1","name":"Ada","token":"[redacted]"}',
      truncated: false,
      errorCode: null,
      message: null,
      request: request_,
      ...userPacksDb.toolAnswers[tool.key],
    }
    return HttpResponse.json(result)
  }),
]
