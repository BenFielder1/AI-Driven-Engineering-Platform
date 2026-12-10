#!/usr/bin/env node
// FR-504: generates docs/reference/consumer-api.md from backend/openapi/consumer-api.json (the committed contract of the
// consumer API). Plain Node, no dependencies, deterministic: the same contract always gives the same bytes (no dates,
// no absolute paths, a fixed sort order, LF line endings).
//
// Usage:  node scripts/gen-consumer-api-docs.mjs            write docs/reference/consumer-api.md
//         node scripts/gen-consumer-api-docs.mjs --check    exit 1 when the file on disk differs from the output
//
// scripts/ci/check-generated.sh runs it (target `contract`), so CI fails when a route changes and the doc isn't
// regenerated and committed.
import { readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = join(dirname(fileURLToPath(import.meta.url)), '..')
const specPath = join(root, 'backend', 'openapi', 'consumer-api.json')
const outPath = join(root, 'docs', 'reference', 'consumer-api.md')

const spec = JSON.parse(readFileSync(specPath, 'utf8'))
const schemas = spec.components?.schemas ?? {}
const methodOrder = ['get', 'post', 'put', 'patch', 'delete']

/** Text with its internal requirement-ID prefix dropped and angle brackets escaped (kramdown reads `<slug>` as HTML). */
const esc = (text) =>
  String(text ?? '')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/^(?:FR-\d+(?:, FR-\d+)*|§[\d.]+): (.)/u, (_, first) => first.toUpperCase())
    .split('`')
    .map((part, i) => (i % 2 === 0 ? part.replace(/</g, '&lt;').replace(/>/g, '&gt;') : part))
    .join('`')

/** One line of text safe inside a Markdown table cell. */
const cell = (text) =>
  esc(text)
    .replace(/\r?\n+/g, ' ')
    .replace(/\s+/g, ' ')
    .replace(/\|/g, '\\|')
    .replace(/\{\{/g, '{ {')
    .trim()

const code = (text) => '`' + String(text).replace(/`/g, '') + '`'

const refName = (ref) => ref.slice(ref.lastIndexOf('/') + 1)

/** A short type for a schema: `string (uuid)`, `ConsumerRunDto[]`, `string or null`. */
function typeOf(schema) {
  if (!schema) return 'any'
  if (schema.$ref) return `[${refName(schema.$ref)}](#${refName(schema.$ref).toLowerCase()})`
  if (schema.oneOf || schema.anyOf) {
    const all = schema.oneOf ?? schema.anyOf
    const parts = all.filter((p) => p.type !== 'null')
    return parts.map(typeOf).join(' or ') + (parts.length < all.length ? ' or null' : '')
  }
  if (schema.allOf) return schema.allOf.map(typeOf).join(' and ')
  const types = Array.isArray(schema.type) ? schema.type : schema.type ? [schema.type] : []
  const shown = types
    .filter((t) => t !== 'null')
    .map((t) => {
      if (t === 'array') return `${typeOf(schema.items)}[]`
      if (t === 'object' && schema.additionalProperties && schema.additionalProperties !== true) {
        return `map of ${typeOf(schema.additionalProperties)}`
      }
      return schema.format && t !== 'object' ? `${t} (${schema.format})` : t
    })
  const nullable = types.includes('null')
  if (shown.length === 0) return nullable ? 'null' : 'any'
  return shown.join(' or ') + (nullable ? ' or null' : '')
}

const lines = []
const out = (text = '') => lines.push(text)

// Codes named in descriptions: UPPER_SNAKE words that are error codes.
const notCodes = new Set(['JSON', 'HTTP', 'HTTPS', 'ASCII', 'UTC', 'URL', 'JWT', 'ISO'])
const knownSingleWord = new Set(['UNAUTHENTICATED', 'VALIDATION', 'CONFLICT'])
function codesIn(text) {
  const found = new Set()
  for (const m of String(text ?? '').matchAll(/\b[A-Z][A-Z0-9]*(?:_[A-Z0-9]+)*\b/g)) {
    const word = m[0]
    if (notCodes.has(word) || /^FR\b|^D$/.test(word)) continue
    if (word.includes('_') || knownSingleWord.has(word)) found.add(word)
  }
  return found
}

// Operations, grouped by tag in the document's tag order, then by path and method.
const operations = []
for (const [path, item] of Object.entries(spec.paths ?? {})) {
  for (const method of methodOrder) {
    if (item[method]) operations.push({ path, method, op: item[method], shared: item.parameters ?? [] })
  }
}
const tagOrder = (spec.tags ?? []).map((t) => t.name)
const rank = (tag) => {
  const i = tagOrder.indexOf(tag)
  return i < 0 ? tagOrder.length : i
}
operations.sort((a, b) => {
  const ta = a.op.tags?.[0] ?? ''
  const tb = b.op.tags?.[0] ?? ''
  return (
    rank(ta) - rank(tb) ||
    ta.localeCompare(tb, 'en') ||
    (a.path < b.path ? -1 : a.path > b.path ? 1 : 0) ||
    methodOrder.indexOf(a.method) - methodOrder.indexOf(b.method)
  )
})
const apiOps = operations.filter((o) => o.path.startsWith('/v1/'))
const healthOps = operations.filter((o) => !o.path.startsWith('/v1/'))

const flow = spec.components?.securitySchemes?.oauth2?.flows?.clientCredentials
const anchor = (o) => `${o.method}-${o.path}`.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '')

out('---')
out('title: Consumer API')
out('parent: Reference')
out('nav_order: 9')
out('---')
out()
out('{% raw %}')
out('<!-- Generated from backend/openapi/consumer-api.json by scripts/gen-consumer-api-docs.mjs (FR-504).')
out('     Don\'t edit by hand: run `node scripts/gen-consumer-api-docs.mjs` and commit the result. CI fails when it is stale. -->')
out()
out('# Consumer API reference')
out()
out(esc(spec.info?.description))
out()
out(`Contract version: ${code(spec.info?.version ?? '')}. Changes after 1.0.0 are additive within \`/v1\`. For a walk-through with code, see [Integrate a workflow](../guides/integrate-a-workflow.md). For the token endpoint and registration, see [OAuth and registration](oauth.md).`)
out()
out('## Basics')
out()
out('| Topic | Detail |')
out('| --- | --- |')
out(`| Base URL | The consumer host: \`https://api.tevrin.dev\` on production, \`http://localhost:8082\` on the local cluster, \`http://localhost:5082\` in the dev loop |`)
out(`| Authentication | OAuth 2 client credentials. Token URL: ${code(flow?.tokenUrl ?? '')} on the hosted product. Send \`Authorization: Bearer <access_token>\` |`)
out('| Scope | Each workflow has the scope `pack:<slug>`. Request it at the token endpoint |')
out('| Content type | Requests and responses are `application/json`. Errors are `application/problem+json` |')
out('| Request size | At most 1 MB |')
out('| Rate limit | 120 requests per minute per app. Over it: 429 `RATE_LIMITED` with `Retry-After` |')
out('| `Idempotency-Key` | Optional request header on `POST /v1/workflows/{slug}/runs`: 1 to 128 visible ASCII characters |')
out('| `Idempotency-Replayed` | Response header, `true`, on the 200 that repeats an earlier start |')
out('| `Location` | Response header on a created run: `/v1/runs/{runId}` |')
out('| `Retry-After` | Response header on 429: whole seconds to wait |')
out('| `WWW-Authenticate` | Response header on 401 and 403 (RFC 6750): `Bearer`, with `error="invalid_token"` or `error="insufficient_scope", scope="pack:<slug>"` |')
out()
out('Every error has this body, and `errorCode` is the value to branch on:')
out()
out('```json')
out('{ "type": "…", "title": "…", "status": 409, "detail": "…", "errorCode": "RUN_ALREADY_ACTIVE", "traceId": "…" }')
out('```')
out()

out('## Routes')
out()
out('| Method | Path | Operation | Summary |')
out('| --- | --- | --- | --- |')
const firstSentence = (text) => {
  const t = String(text ?? '').replace(/\s+/g, ' ').trim()
  const cut = t.search(/(?<=[a-z0-9)`])\.\s/)
  return cut < 0 ? t : t.slice(0, cut + 1)
}
for (const o of apiOps) {
  out(`| ${o.method.toUpperCase()} | [${code(o.path)}](#${anchor(o)}) | ${code(o.op.operationId ?? '')} | ${cell(firstSentence(o.op.summary))} |`)
}
for (const o of healthOps) {
  out(`| ${o.method.toUpperCase()} | ${code(o.path)} | ${code(o.op.operationId ?? '')} | ${cell(firstSentence(o.op.summary) || 'Health check (no token needed).')} |`)
}
out()

out('## Route details')
const errorUse = new Map() // code -> Set of "METHOD path"
let currentTag
for (const o of apiOps) {
  const tag = o.op.tags?.[0] ?? ''
  if (tag !== currentTag) {
    currentTag = tag
    out()
    out(`### ${tag}`)
  }
  const { op } = o
  out()
  out(`#### ${o.method.toUpperCase()} ${o.path}`)
  out()
  out(`<a id="${anchor(o)}"></a>`)
  out()
  out(`Operation ${code(op.operationId ?? '')}. ${esc(op.summary).replace(/\s+/g, ' ').trim()}`)
  if (op.description) {
    out()
    out(esc(op.description).trim())
  }

  // Path parameters that the document doesn't list are read from the path template.
  const params = [...o.shared, ...(op.parameters ?? [])]
  const named = new Set(params.map((p) => `${p.in}:${p.name}`))
  for (const m of o.path.matchAll(/\{([^}]+)\}/g)) {
    if (!named.has(`path:${m[1]}`)) params.unshift({ name: m[1], in: 'path', required: true, schema: { type: 'string' } })
  }
  if (params.length > 0) {
    out()
    out('| Parameter | In | Required | Type | Description |')
    out('| --- | --- | --- | --- | --- |')
    for (const p of params) {
      out(`| ${code(p.name)} | ${p.in} | ${p.required || p.in === 'path' ? 'yes' : 'no'} | ${cell(typeOf(p.schema))} | ${cell(p.description)} |`)
    }
  }
  if (o.method === 'post' && o.path === '/v1/workflows/{slug}/runs') {
    out()
    out('Header `Idempotency-Key` (optional): see [Basics](#basics).')
  }

  const body = op.requestBody?.content?.['application/json']?.schema
  if (body) {
    out()
    out(`Request body (\`application/json\`${op.requestBody.required ? ', required' : ''}): ${typeOf(body)}`)
  }

  out()
  out('| Status | Meaning | Body | Headers |')
  out('| --- | --- | --- | --- |')
  for (const status of Object.keys(op.responses ?? {}).sort()) {
    const r = op.responses[status]
    const content = r.content ? Object.entries(r.content)[0] : undefined
    const bodyType = content ? `${typeOf(content[1].schema)}` : ''
    const headers = Object.keys(r.headers ?? {}).sort().map(code).join(', ')
    out(`| ${status} | ${cell(r.description)} | ${bodyType} | ${headers} |`)
    for (const word of codesIn(r.description)) {
      if (!errorUse.has(word)) errorUse.set(word, new Set())
      errorUse.get(word).add(`${o.method.toUpperCase()} ${o.path}`)
    }
  }
  for (const word of codesIn(op.summary)) {
    if (!errorUse.has(word)) errorUse.set(word, new Set())
    errorUse.get(word).add(`${o.method.toUpperCase()} ${o.path}`)
  }
}

out()
out('## Errors named in the contract')
out()
out('These `errorCode` values appear in the route descriptions above. [Integrate a workflow](../guides/integrate-a-workflow.md#errors-and-what-to-do) says what to do about each one. Any route can also answer `UNAUTHENTICATED`, `APP_DISABLED`, `INSUFFICIENT_SCOPE`, `ACCESS_REVOKED` and `RATE_LIMITED`.')
out()
out('| Code | Routes that name it |')
out('| --- | --- |')
for (const word of [...errorUse.keys()].sort()) {
  const routes = [...errorUse.get(word)].sort()
  out(`| ${code(word)} | ${routes.length > 6 ? `${routes.length} routes` : routes.map(code).join(', ')} |`)
}

out()
out('## Schemas')
for (const name of Object.keys(schemas).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0))) {
  const schema = schemas[name]
  out()
  out(`### ${name}`)
  out()
  out(`<a id="${name.toLowerCase()}"></a>`)
  out()
  if (schema.description) {
    out(esc(schema.description).replace(/\s+/g, ' ').trim())
    out()
  }
  if (schema.enum) {
    out(`One of: ${schema.enum.map((v) => code(v)).join(', ')}.`)
    continue
  }
  if (schema.properties) {
    const required = new Set(schema.required ?? [])
    out('| Property | Type | Required | Description |')
    out('| --- | --- | --- | --- |')
    for (const prop of Object.keys(schema.properties)) {
      const p = schema.properties[prop]
      const extra = p.enum ? ` One of: ${p.enum.join(', ')}.` : ''
      out(`| ${code(prop)} | ${cell(typeOf(p))} | ${required.has(prop) ? 'yes' : 'no'} | ${cell((p.description ?? '') + extra)} |`)
    }
  } else {
    out(`Type: ${typeOf(schema)}`)
  }
}
out()
out('{% endraw %}')

const text = lines.join('\n') + '\n'
if (process.argv.includes('--check')) {
  let current = ''
  try {
    current = readFileSync(outPath, 'utf8').replace(/\r\n/g, '\n')
  } catch {
    // a missing file differs
  }
  if (current !== text) {
    console.error('docs/reference/consumer-api.md is out of date: run `node scripts/gen-consumer-api-docs.mjs` and commit it.')
    process.exit(1)
  }
  console.log('docs/reference/consumer-api.md is up to date.')
} else {
  writeFileSync(outPath, text, 'utf8')
  console.log(`Wrote ${outPath.slice(root.length + 1).replace(/\\/g, '/')}`)
}
