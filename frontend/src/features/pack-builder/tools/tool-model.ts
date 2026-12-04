import type { ToolTier } from '../pack-api'

/**
 * FR-455, §4.107: the HTTP tool rules the editor checks before saving (the API checks them all again, and resolves the
 * host at call time). Pure, so the mocks and tests share them.
 */

export const toolMethods = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE'] as const
export type ToolMethod = (typeof toolMethods)[number]

export const toolTiers: readonly ToolTier[] = ['read', 'write', 'destructive']

const tierRank: Record<ToolTier, number> = { read: 0, write: 1, destructive: 2 }

/** §4.107: `read` for GET, `write` for POST, PUT and PATCH, `destructive` for DELETE. */
export function minimumTier(method: string): ToolTier {
  if (method === 'GET') {
    return 'read'
  }
  return method === 'DELETE' ? 'destructive' : 'write'
}

/** The author may raise the tier, not lower it. */
export const tierAllowed = (method: string, tier: ToolTier) => tierRank[tier] >= tierRank[minimumTier(method)]

export const tierLabels: Record<ToolTier, string> = { read: 'Read', write: 'Write', destructive: 'Destructive' }

/** What each tier means when an agent calls the tool (0.8.0 tool policy and approvals). */
export const tierExplanations: Record<ToolTier, string> = {
  read: 'Only reads data. It runs whenever the stage’s tool policy allows tools.',
  write: 'Creates or changes data. It runs only when the stage’s tool policy allows writes.',
  destructive: 'May delete or overwrite data. Every call waits for a person to approve it first, and a test asks you to confirm.',
}

/** §4.107: a secret name, as `{{secret.NAME}}` names it. */
export const secretNamePattern = /^[A-Za-z_][A-Za-z0-9_]{0,63}$/

export function secretNameProblem(name: string): string | null {
  if (name.trim() === '') {
    return 'Enter a name.'
  }
  return secretNamePattern.test(name) ? null : 'Use 1–64 letters, digits and underscores, starting with a letter or underscore.'
}

/** The text a header value uses to send secret `name`. */
export const secretPlaceholder = (name: string) => `{{secret.${name}}}`

/** The secrets header values name, each once, in order of first use. */
export function secretNamesIn(values: Iterable<string>): string[] {
  const names: string[] = []
  for (const value of values) {
    for (const match of value.matchAll(/\{\{secret\.([A-Za-z_][A-Za-z0-9_]{0,63})\}\}/g)) {
      const name = match[1]
      if (name !== undefined && !names.includes(name)) {
        names.push(name)
      }
    }
  }
  return names
}

/** One header row of the editor. */
export interface HeaderRow {
  name: string
  value: string
}

export const headersOf = (rows: readonly HeaderRow[]): Record<string, string> =>
  Object.fromEntries(rows.filter((r) => r.name.trim() !== '').map((r) => [r.name.trim(), r.value]))

export const rowsOf = (headers: Record<string, string>): HeaderRow[] => Object.entries(headers).map(([name, value]) => ({ name, value }))

const reservedHeaders = new Set(['host', 'content-length', 'transfer-encoding', 'connection', 'cookie'])
const headerNamePattern = /^[A-Za-z0-9!#$%&'*+.^_`|~-]+$/

/** §4.107: problems with header rows, by row index (blank, malformed, reserved or repeated names). */
export function headerProblems(rows: readonly HeaderRow[]): Map<number, string> {
  const problems = new Map<number, string>()
  const seen = new Set<string>()
  rows.forEach((row, i) => {
    const name = row.name.trim()
    const lower = name.toLowerCase()
    if (name === '') {
      if (row.value.trim() !== '') {
        problems.set(i, 'Enter the header name.')
      }
    } else if (!headerNamePattern.test(name)) {
      problems.set(i, 'A header name has no spaces or punctuation other than - and _.')
    } else if (reservedHeaders.has(lower) || lower.startsWith('proxy-')) {
      problems.set(i, `${name} is set by Tevrin and can’t be set here.`)
    } else if (seen.has(lower)) {
      problems.set(i, `${name} is listed twice.`)
    }
    seen.add(lower)
  })
  return problems
}

/** The `{name}` placeholders of a URL template, in order. */
export function urlPlaceholders(url: string): string[] {
  return [...url.matchAll(/\{([^{}]*)\}/g)].map((m) => m[1] ?? '')
}

const scalarTypes = new Set(['string', 'number', 'integer', 'boolean'])

/** The input schema's top-level scalar properties, which URL placeholders may name. */
export function scalarProperties(schema: unknown): string[] {
  const properties = (schema as { properties?: unknown } | null)?.properties
  if (typeof properties !== 'object' || properties === null) {
    return []
  }
  return Object.entries(properties as Record<string, unknown>)
    .filter(([, p]) => scalarTypes.has(String((p as { type?: unknown } | null)?.type)))
    .map(([name]) => name)
}

/**
 * §4.107: the URL template's problem, if any: HTTPS to a fixed host (port 443), with `{name}` placeholders only in the path
 * and query, each naming a top-level string, number, integer or boolean property of the input schema.
 */
export function urlProblem(url: string, schema: unknown): string | null {
  const text = url.trim()
  if (text === '') {
    return 'Enter the URL.'
  }
  const match = /^https:\/\/([^/?#]*)(.*)$/i.exec(text)
  if (!match) {
    return 'Use an https:// URL.'
  }
  const authority = match[1] ?? ''
  if (authority.includes('{')) {
    return 'The host is fixed: placeholders go in the path or query only.'
  }
  if (authority === '' || (authority.includes(':') && !authority.endsWith(':443'))) {
    return authority === '' ? 'Enter the host.' : 'Only port 443 is allowed.'
  }
  const allowed = scalarProperties(schema)
  const unknown = urlPlaceholders(match[2] ?? '').filter((name) => !allowed.includes(name))
  if (unknown.length > 0) {
    return `{${unknown[0] ?? ''}} isn't a text, number or yes/no field of the input schema.`
  }
  return null
}
