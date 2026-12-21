import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { currentUser } from './auth'
import { problem } from './problem'
import { record } from './projects'
import { mockRuleCatalogue, ruleDiagnostics, runRule } from './user-pack-rule-model'
import { userPacksDb } from './user-pack-store'
import { packAccess, validation } from './user-packs'

/**
 * FR-514, FR-520 (1.0.0 M94): the rule tester and the catalogue, as UserPackRuleEndpoints answer them. The test runs
 * the saved rule, or the definition in the body, on sample inputs or a saved example (Contributors and up). The rate
 * limit comes first, per user: at most 10 tests in a minute (the 11th is 429 RATE_LIMITED, as the API's per-user limiter
 * refuses before the endpoint runs). Definition problems come back as `diagnostics` and nothing runs.
 */

const TEST_LIMIT = 10
const WINDOW_MS = 60_000
const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

export const userPackRuleHandlers = [
  http.get('*/api/rules/catalogue', () => HttpResponse.json(mockRuleCatalogue)),
  http.post('*/api/engine-projects/:id/pack/rules/:key/test', async ({ request, params }) => {
    const userId = currentUser()?.id ?? ''
    const now = Date.now()
    if (userPacksDb.ruleTests.filter((t) => t.userId === userId && now - t.at < WINDOW_MS).length >= TEST_LIMIT) {
      return problem(429, 'RATE_LIMITED', 'Too many rule tests.', { headers: { 'Retry-After': '30' } })
    }
    const r = packAccess(params.id, request, true)
    if (r instanceof Response) {
      return r
    }
    const key = String(params.key)
    if (!/^[a-z][a-z0-9-]{1,39}$/.test(key)) {
      return validation({ key: ['The key must be lower case, 2–40 characters.'] })
    }
    const body = (await record(request)) as Schemas['TestPackRuleRequest']
    const saved = r.pack.rules.find((x) => x.key === key)
    if (!saved && (body.definition === null || body.definition === undefined)) {
      return problem(404, 'NOT_FOUND', `'${key}' was not found in this pack.`)
    }
    userPacksDb.ruleTests.push({ projectId: r.a.project.id, userId, at: now, key, body })
    const definition = body.definition ?? saved?.definition
    let inputs: unknown = {}
    let expected: string[] | null = null
    if (body.example !== null) {
      const example = (Array.isArray(saved?.examples) ? saved.examples : []).filter(isRecord).find((e) => e.name === body.example)
      if (!example) {
        return validation({ example: [`The rule has no saved example '${body.example}'.`] })
      }
      inputs = example.inputs
      expected = Array.isArray(example.findings) ? example.findings.map(String) : []
    } else if (body.inputs !== null && body.inputs !== undefined) {
      if (!isRecord(body.inputs)) {
        return validation({ inputs: ['The inputs are a JSON object by input name.'] })
      }
      inputs = body.inputs
    }
    const diagnostics = ruleDiagnostics({ key, type: body.type ?? saved?.type ?? 'check', definition, examples: [] })
    if (diagnostics.length > 0) {
      return HttpResponse.json<Schemas['PackRuleTestResultDto']>({ diagnostics, findings: [], output: null, trace: [], error: null, limitHit: false, steps: 0, expected, passed: false })
    }
    const result = runRule(key, definition, inputs, body.type ?? saved?.type ?? 'check')
    const passed = expected === null ? result.passed : result.findings.length === expected.length && result.findings.every((f, i) => f === expected[i])
    return HttpResponse.json<Schemas['PackRuleTestResultDto']>({ ...result, expected, passed })
  }),
]
