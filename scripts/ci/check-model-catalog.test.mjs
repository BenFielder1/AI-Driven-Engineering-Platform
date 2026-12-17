// FR-603: tests for scripts/ci/check-model-catalog.mjs with fixture lists and a fake fetch (no network).
// Usage: node --test scripts/ci/check-model-catalog.test.mjs (from the repo root; CI runs it in the `scripts` job).
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import {
  FAMILIES,
  PROVIDERS,
  catalogPath,
  compareProvider,
  compareVersions,
  describeError,
  listModels,
  renderReport,
  run,
} from './check-model-catalog.mjs'

const catalog = JSON.parse(readFileSync(catalogPath, 'utf8'))

const json = (body, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })

test('the catalog file names every provider the script checks, and the script knows every catalog provider', () => {
  assert.deepEqual(Object.keys(catalog).sort(), PROVIDERS.map((p) => p.id).sort())
  assert.deepEqual(Object.keys(FAMILIES).sort(), PROVIDERS.map((p) => p.id).sort())
})

test('every catalog id (bar OpenRouter) matches its provider family pattern, so new-model detection covers it', () => {
  for (const [provider, ids] of Object.entries(catalog)) {
    for (const id of ids) assert.match(id, FAMILIES[provider], `${provider} ${id}`)
  }
})

test('compareVersions orders dotted and dashed versions', () => {
  assert.ok(compareVersions('5-5', '5') > 0)
  assert.ok(compareVersions('4-5', '5') < 0)
  assert.equal(compareVersions('6', '6.0'), 0)
  assert.ok(compareVersions('6.10', '6.9') > 0)
})

test('no differences when the provider lists exactly the catalog', () => {
  assert.deepEqual(compareProvider('anthropic', catalog.anthropic, [...catalog.anthropic]), { retired: [], added: [] })
})

test('a dated snapshot counts as listed', () => {
  const listed = catalog.anthropic.map((id) => (id === 'claude-haiku-4-5' ? 'claude-haiku-4-5-20251001' : id))
  assert.deepEqual(compareProvider('anthropic', catalog.anthropic, listed).retired, [])
})

test('Anthropic: retired ids and new ids of tracked tiers, ignoring older generations and untracked tiers', () => {
  const listed = [
    ...catalog.anthropic.filter((id) => id !== 'claude-opus-5'),
    'claude-opus-5-6', // new, opus tier at or above 5
    'claude-sonnet-6-20270101', // new, dated snapshot stripped
    'claude-sonnet-4-5', // older than the sonnet floor (5)
    'claude-3-7-sonnet-20250219', // old naming, no match
    'claude-sonata-6', // untracked tier
  ]
  assert.deepEqual(compareProvider('anthropic', catalog.anthropic, listed), {
    retired: ['claude-opus-5'],
    added: ['claude-opus-5-6', 'claude-sonnet-6'],
  })
})

test('OpenAI: new gpt-6+ models, not mini/audio variants or older generations', () => {
  const listed = [
    ...catalog.openai.filter((id) => id !== 'gpt-6.1-sol'),
    'gpt-6.4-nova',
    'gpt-7',
    'gpt-6-astra-mini',
    'gpt-6-astra-2026-08-01',
    'gpt-5.5',
    'text-embedding-3-large',
    'gpt-realtime',
  ]
  assert.deepEqual(compareProvider('openai', catalog.openai, listed), {
    retired: ['gpt-6.1-sol'],
    added: ['gpt-6.4-nova', 'gpt-7'],
  })
})

test('Gemini, xAI and Mistral filters', () => {
  assert.deepEqual(
    compareProvider('gemini', catalog.gemini, [
      ...catalog.gemini,
      'gemini-4-flash',
      'gemini-3.8-flash-lite',
      'gemini-3.5-pro',
      'gemini-embedding-001',
    ]),
    { retired: [], added: ['gemini-4-flash'] },
  )
  assert.deepEqual(
    compareProvider('xai', catalog.xai, ['grok-4.7', 'grok-4.8', 'grok-4.7-fast', 'grok-3', 'grok-4.1']),
    { retired: ['grok-4.3'], added: ['grok-4.8'] },
  )
  assert.deepEqual(
    compareProvider('mistral', catalog.mistral, ['mistral-large-4-0', 'mistral-large-4-1', 'mistral-large-2411', 'mistral-small-4-0']),
    { retired: [], added: ['mistral-large-4-1'] },
  )
})

test('listModels follows Anthropic pagination and sends the key only as a header', async () => {
  const calls = []
  const fake = async (url, init) => {
    calls.push({ url, headers: init.headers })
    const after = new URL(url).searchParams.get('after_id')
    return after
      ? json({ data: [{ id: 'b' }], has_more: false, last_id: 'b' })
      : json({ data: [{ id: 'a' }], has_more: true, last_id: 'a' })
  }
  assert.deepEqual(await listModels('anthropic', 'fake-anthropic-key', fake), ['a', 'b'])
  assert.equal(calls.length, 2)
  assert.equal(calls[0].headers['x-api-key'], 'fake-anthropic-key')
  assert.equal(calls[0].headers['anthropic-version'], '2023-06-01')
  for (const c of calls) assert.ok(!c.url.includes('fake-anthropic-key'))
})

test('listModels follows Gemini pageToken, strips models/, and keeps the key out of the URL', async () => {
  const calls = []
  const fake = async (url, init) => {
    calls.push({ url, headers: init.headers })
    return new URL(url).searchParams.get('pageToken')
      ? json({ models: [{ name: 'models/gemini-4-neon' }] })
      : json({ models: [{ name: 'models/gemini-4-carbon' }], nextPageToken: 't2' })
  }
  assert.deepEqual(await listModels('gemini', 'g-key', fake), ['gemini-4-carbon', 'gemini-4-neon'])
  assert.equal(calls[0].headers['x-goog-api-key'], 'g-key')
  for (const c of calls) assert.ok(!c.url.includes('g-key') && !c.url.includes('key='))
})

test('listModels: bearer auth, Mistral aliases, OpenRouter without a key', async () => {
  let seen
  const fake = async (url, init) => {
    seen = init.headers
    return json({ data: [{ id: 'mistral-large-2411', aliases: ['mistral-large-4-0'] }] })
  }
  assert.deepEqual(await listModels('mistral', 'm-key', fake), ['mistral-large-2411', 'mistral-large-4-0'])
  assert.equal(seen.authorization, 'Bearer m-key')
  await listModels('openrouter', undefined, fake)
  assert.equal(seen.authorization, undefined)
})

test('run skips providers without a secret, reports errors without provider bodies, and the report reflects both', async () => {
  const env = { CATALOG_XAI_API_KEY: 'xai-secret-123', CATALOG_MISTRAL_API_KEY: 'mis-key' }
  // The provider echoes a masked key fragment, as OpenAI and xAI do: none of the body may reach the log or report.
  const fake = async (url) => {
    if (url.includes('x.ai')) return json({ error: 'Incorrect API key provided: xai-****-123' }, 401)
    if (url.includes('openrouter')) return json({ data: [{ id: 'anthropic/claude-opus-5-5' }] })
    return json({ data: [{ id: 'mistral-large-4-0' }, { id: 'mistral-large-4-1' }] })
  }
  const logs = []
  const results = await run({ env, fetchImpl: fake, catalog, log: (l) => logs.push(l) })
  const byId = Object.fromEntries(results.map((r) => [r.provider, r]))
  assert.equal(byId.anthropic.status, 'skipped')
  assert.equal(byId.openai.status, 'skipped')
  assert.equal(byId.gemini.status, 'skipped')
  assert.equal(byId.xai.status, 'error')
  assert.equal(byId.xai.error, 'HTTP 401: key rejected')
  assert.deepEqual(byId.mistral.added, ['mistral-large-4-1'])
  assert.equal(byId.openrouter.status, 'checked')
  assert.ok(!logs.join('\n').includes('xai-secret-123'))
  assert.ok(!logs.join('\n').includes('Incorrect API key') && !logs.join('\n').includes('-123'))

  const { markdown, differences, errors } = renderReport(results, { date: '2026-12-21' })
  assert.equal(differences, true)
  assert.equal(errors, true)
  assert.match(markdown, /Skipped: the `CATALOG_ANTHROPIC_API_KEY` secret is not set\./)
  assert.match(markdown, /\| new \| `mistral-large-4-1` \|/)
  assert.match(markdown, /### xAI\n\nError: HTTP 401: key rejected/)
  assert.ok(!markdown.includes('Incorrect API key') && !markdown.includes('-123'))
})

test('describeError gives fixed text: status reasons, timeouts, and never a raw exception message', async () => {
  const fail = (status) => async () => json({ error: { message: 'key sk-proj-****abcd' } }, status)
  for (const [status, text] of [[403, 'HTTP 403: key rejected'], [429, 'HTTP 429: rate limited'], [503, 'HTTP 503: request failed']]) {
    await assert.rejects(listModels('openai', 'k', fail(status)), (err) => describeError(err) === text)
  }
  const timeout = Object.assign(new Error('timed out sk-proj-****abcd'), { name: 'TimeoutError' })
  assert.equal(describeError(timeout), 'request timed out')
  assert.equal(describeError(new TypeError('fetch failed sk-proj-****abcd')), 'request failed (network error or unreadable response)')
})

test('renderReport: no differences when every checked provider matches', () => {
  const { differences, errors } = renderReport([
    { provider: 'xai', name: 'xAI', status: 'checked', listed: 2, retired: [], added: [] },
    { provider: 'openai', name: 'OpenAI', status: 'skipped', secret: 'CATALOG_OPENAI_API_KEY' },
  ])
  assert.equal(differences, false)
  assert.equal(errors, false)
})
