// FR-603 (CI part): weekly model-catalog drift check. Compares the catalog ids
// (backend/src/Tevrin.Engine.Domain/Llm/catalog-ids.json, kept equal to ModelCatalog.IdsByProvider by a unit test) with
// each provider's list-models endpoint, and writes a Markdown report.
//
// Usage (from the repo root):  node scripts/ci/check-model-catalog.mjs [--report <file>]
//   Keys come from CATALOG_ANTHROPIC_API_KEY, CATALOG_OPENAI_API_KEY, CATALOG_GEMINI_API_KEY, CATALOG_XAI_API_KEY and
//   CATALOG_MISTRAL_API_KEY. A provider whose key is unset is skipped and the report says so. OpenRouter's list is
//   public, so it needs no key. Keys are sent only in headers (Gemini's too: x-goog-api-key, never the URL), masked
//   in the Actions log with ::add-mask::. A failed call reports only the provider, HTTP status and a fixed message;
//   provider response bodies and raw exception text are never logged or reported (the report can become a public issue).
//   Writes the report to --report (the issue body), appends it to $GITHUB_STEP_SUMMARY, and sets `differences` and
//   `errors` (true|false) in $GITHUB_OUTPUT. Exit 0 unless the script itself breaks: the workflow decides what to do.
//
// Two kinds of difference are reported per provider:
//   - retired: a catalog id the provider no longer lists (neither the id nor a dated snapshot `<id>-YYYYMMDD` /
//     `<id>-YYYY-MM-DD`), so it was retired or renamed.
//   - new: a listed id the catalog lacks, but only in a family the catalog already tracks and at or above that
//     family's lowest catalog version. Providers list hundreds of ids (dated snapshots, previews, audio, embeddings,
//     older generations), so without this filter every report would be noise. Each provider has one anchored pattern
//     (FAMILIES below) with a `version` group and an optional `family` group (default: the provider). A listed id is
//     "new" when it matches, its family has catalog ids, and its version is >= the lowest catalog version of that
//     family. Dated snapshot suffixes are stripped first, and suffixed variants (-mini, -preview, -fast ...) don't
//     match. A brand-new family (a new tier name) isn't flagged: that is a catalog decision, not drift.
//
// No dependencies: Node 24 only (global fetch).
import { readFileSync, appendFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
export const catalogPath = join(root, 'backend', 'src', 'Tevrin.Engine.Domain', 'Llm', 'catalog-ids.json')

// Versions use '.' or '-' between numbers (claude-opus-5-5 is 5.5, gpt-6.3-astra is 6.3). Version parts are at most
// two digits, so date-like ids (mistral-large-2411) are not read as versions.
export const FAMILIES = {
  anthropic: /^claude-(?<family>[a-z]+)-(?<version>\d{1,2}(?:-\d{1,2})?)$/, // per tier: opus, sonnet, haiku, fable
  openai: /^gpt-(?<version>\d{1,2}(?:\.\d{1,2})?)(?:-[a-z]+)?$/, // gpt-6.3-astra, gpt-6-luna; not gpt-6-astra-mini
  gemini: /^gemini-(?<version>\d{1,2}(?:\.\d{1,2})?)-[a-z]+$/, // gemini-4-carbon, gemini-3.8-flash; not -flash-lite
  xai: /^grok-(?<version>\d{1,2}(?:\.\d{1,2})?)$/, // grok-4.7; not grok-4.7-fast
  mistral: /^mistral-(?<family>[a-z]+)-(?<version>\d{1,2}(?:-\d{1,2})?)$/, // per size: mistral-large-4-0
  openrouter: null, // the catalog tracks no OpenRouter ids (users pick from its live list)
}

export const PROVIDERS = [
  { id: 'anthropic', name: 'Anthropic', secret: 'CATALOG_ANTHROPIC_API_KEY' },
  { id: 'openai', name: 'OpenAI', secret: 'CATALOG_OPENAI_API_KEY' },
  { id: 'gemini', name: 'Gemini', secret: 'CATALOG_GEMINI_API_KEY' },
  { id: 'xai', name: 'xAI', secret: 'CATALOG_XAI_API_KEY' },
  { id: 'mistral', name: 'Mistral', secret: 'CATALOG_MISTRAL_API_KEY' },
  { id: 'openrouter', name: 'OpenRouter', secret: null },
]

const DATED = /-(?:\d{8}|\d{4}-\d{2}-\d{2})$/

export const stripDate = (id) => id.replace(DATED, '')

const parseVersion = (v) => v.split(/[.-]/).map(Number)

export function compareVersions(a, b) {
  const x = parseVersion(a)
  const y = parseVersion(b)
  for (let i = 0; i < Math.max(x.length, y.length); i++) {
    const d = (x[i] ?? 0) - (y[i] ?? 0)
    if (d !== 0) return d
  }
  return 0
}

function classify(pattern, provider, id) {
  const m = pattern?.exec(id)
  if (!m) return null
  return { family: m.groups.family ?? provider, version: m.groups.version }
}

/** Compares one provider's catalog ids with its listed ids. Returns sorted { retired, added }. */
export function compareProvider(provider, catalogIds, listedIds, pattern = FAMILIES[provider]) {
  const listed = new Set(listedIds)
  const undated = new Set(listedIds.map(stripDate))
  const catalog = new Set(catalogIds)

  const retired = catalogIds.filter((id) => !listed.has(id) && !undated.has(id)).sort()

  const floors = new Map()
  for (const id of catalogIds) {
    const c = classify(pattern, provider, id)
    if (!c) continue
    const floor = floors.get(c.family)
    if (floor === undefined || compareVersions(c.version, floor) < 0) floors.set(c.family, c.version)
  }

  const added = [...undated]
    .filter((id) => {
      if (catalog.has(id)) return false
      const c = classify(pattern, provider, id)
      if (!c || !floors.has(c.family)) return false
      return compareVersions(c.version, floors.get(c.family)) >= 0
    })
    .sort()

  return { retired, added }
}

// ---- Fetching -------------------------------------------------------------------------------------------------------

const MAX_PAGES = 50

// A provider's error body is never read, logged or reported: some echo a masked key fragment (sk-proj-****abcd), and
// the report becomes a public issue. Only the HTTP status and a fixed message are kept.
export class ProviderHttpError extends Error {
  constructor(status) {
    const reason = status === 401 || status === 403 ? 'key rejected' : status === 429 ? 'rate limited' : 'request failed'
    super(`HTTP ${status}: ${reason}`)
    this.status = status
  }
}

/** The fixed text reported for a failed provider call: never a response body or a raw exception message. */
export function describeError(err) {
  if (err instanceof ProviderHttpError) return err.message
  if (err?.name === 'TimeoutError' || err?.name === 'AbortError') return 'request timed out'
  return 'request failed (network error or unreadable response)'
}

async function getJson(fetchImpl, url, headers) {
  const res = await fetchImpl(url, { headers, signal: AbortSignal.timeout(30_000) })
  if (!res.ok) {
    await res.body?.cancel().catch(() => {})
    throw new ProviderHttpError(res.status)
  }
  return res.json()
}

/** Lists a provider's model ids, following pagination. `fetchImpl` is injectable for tests. */
export async function listModels(provider, key, fetchImpl = fetch) {
  const ids = []
  switch (provider) {
    case 'anthropic': {
      const headers = { 'x-api-key': key, 'anthropic-version': '2023-06-01' }
      let after = null
      for (let page = 0; page < MAX_PAGES; page++) {
        const url = new URL('https://api.anthropic.com/v1/models')
        url.searchParams.set('limit', '1000')
        if (after) url.searchParams.set('after_id', after)
        const body = await getJson(fetchImpl, url.href, headers)
        for (const m of body.data ?? []) ids.push(m.id)
        if (!body.has_more || !body.last_id) return ids
        after = body.last_id
      }
      throw new Error('anthropic: too many pages')
    }
    case 'gemini': {
      const headers = { 'x-goog-api-key': key }
      let token = null
      for (let page = 0; page < MAX_PAGES; page++) {
        const url = new URL('https://generativelanguage.googleapis.com/v1beta/models')
        url.searchParams.set('pageSize', '1000')
        if (token) url.searchParams.set('pageToken', token)
        const body = await getJson(fetchImpl, url.href, headers)
        for (const m of body.models ?? []) ids.push(String(m.name).replace(/^models\//, ''))
        if (!body.nextPageToken) return ids
        token = body.nextPageToken
      }
      throw new Error('gemini: too many pages')
    }
    case 'openai':
    case 'xai':
    case 'mistral':
    case 'openrouter': {
      const url = {
        openai: 'https://api.openai.com/v1/models',
        xai: 'https://api.x.ai/v1/models',
        mistral: 'https://api.mistral.ai/v1/models',
        openrouter: 'https://openrouter.ai/api/v1/models',
      }[provider]
      const headers = key ? { authorization: `Bearer ${key}` } : {}
      const body = await getJson(fetchImpl, url, headers)
      for (const m of body.data ?? []) {
        ids.push(m.id)
        // Mistral lists aliases (e.g. mistral-large-latest) beside the id; a catalog id may be one of them.
        for (const alias of m.aliases ?? []) ids.push(alias)
      }
      return ids
    }
    default:
      throw new Error(`unknown provider ${provider}`)
  }
}

// ---- Report ---------------------------------------------------------------------------------------------------------

/**
 * results: [{ provider, name, status: 'checked'|'skipped'|'error', secret?, retired?, added?, listed?, error? }]
 * Returns { markdown, differences, errors }.
 */
export function renderReport(results, { date, runUrl } = {}) {
  const differences = results.some((r) => r.status === 'checked' && (r.retired.length > 0 || r.added.length > 0))
  const errors = results.some((r) => r.status === 'error')
  const lines = ['## Model catalog drift (FR-603)', '']
  lines.push(
    `Checked ${date ?? 'now'} against each provider's list-models endpoint` + (runUrl ? ` ([run](${runUrl})).` : '.'),
    '',
    'Compare with SPEC §4.133 and `backend/src/Tevrin.Engine.Domain/Llm/ModelCatalog.cs`. "Retired" means the provider ' +
      'no longer lists a catalog id; "new" means a model of a family the catalog tracks that the catalog lacks. ' +
      'Tevrin never switches a model by itself: update the catalog (and §4.133) by hand.',
    '',
  )
  for (const r of results) {
    lines.push(`### ${r.name}`, '')
    if (r.status === 'skipped') {
      lines.push(`Skipped: the \`${r.secret}\` secret is not set.`, '')
      continue
    }
    if (r.status === 'error') {
      lines.push(`Error: ${r.error}`, '')
      continue
    }
    if (r.retired.length === 0 && r.added.length === 0) {
      lines.push(`No differences (${r.listed} ids listed).`, '')
      continue
    }
    lines.push(`${r.listed} ids listed.`, '', '| Change | Model id |', '| --- | --- |')
    for (const id of r.retired) lines.push(`| retired or renamed | \`${id}\` |`)
    for (const id of r.added) lines.push(`| new | \`${id}\` |`)
    lines.push('')
  }
  return { markdown: lines.join('\n'), differences, errors }
}

// ---- Main -----------------------------------------------------------------------------------------------------------

export async function run({ env = process.env, fetchImpl = fetch, catalog, log = console.log } = {}) {
  const ids = catalog ?? JSON.parse(readFileSync(catalogPath, 'utf8'))
  const keys = PROVIDERS.map((p) => (p.secret ? env[p.secret] : undefined)).filter(Boolean)
  if (env.GITHUB_ACTIONS === 'true') for (const k of keys) log(`::add-mask::${k}`)

  const results = []
  for (const p of PROVIDERS) {
    const key = p.secret ? env[p.secret] : undefined
    if (p.secret && !key) {
      results.push({ provider: p.id, name: p.name, status: 'skipped', secret: p.secret })
      log(`${p.name}: skipped (${p.secret} not set)`)
      continue
    }
    try {
      const listed = await listModels(p.id, key, fetchImpl)
      const { retired, added } = compareProvider(p.id, ids[p.id] ?? [], listed)
      results.push({ provider: p.id, name: p.name, status: 'checked', listed: listed.length, retired, added })
      log(`${p.name}: ${listed.length} listed, ${retired.length} retired, ${added.length} new`)
    } catch (err) {
      const message = describeError(err)
      results.push({ provider: p.id, name: p.name, status: 'error', error: message })
      log(`${p.name}: error: ${message}`)
    }
  }
  return results
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const reportIdx = process.argv.indexOf('--report')
  const reportFile = reportIdx > 0 ? process.argv[reportIdx + 1] : null
  const results = await run()
  const runUrl = process.env.GITHUB_RUN_ID
    ? `${process.env.GITHUB_SERVER_URL}/${process.env.GITHUB_REPOSITORY}/actions/runs/${process.env.GITHUB_RUN_ID}`
    : undefined
  const { markdown, differences, errors } = renderReport(results, {
    date: new Date().toISOString().slice(0, 10),
    runUrl,
  })
  if (reportFile) writeFileSync(reportFile, markdown + '\n')
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, markdown + '\n')
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `differences=${differences}\nerrors=${errors}\n`)
  if (!process.env.GITHUB_STEP_SUMMARY) console.log('\n' + markdown)
}
