import type { Schemas } from '../../api/client'
import { renderDiagnostics, runRender } from './user-pack-render-model'
import { userPacksDb, type MockRule, type StoredUserPack } from './user-pack-store'

/**
 * FR-513, FR-514, FR-520 (1.0.0 M94): the mock rule checks, as UserPackRules does them: a definition object (`inputs`,
 * `checks`), at most 20 checks and 20 examples (and 256 KB of examples), and the definition diagnostics a save refuses
 * (each a VALIDATION error at `definition.<path>` reading `CODE (at n): message`). Formulas aren't evaluated: a rule
 * "runs" by `userPacksDb.ruleRuns[key]` (no findings by default), and an example fails when that run's findings differ
 * from the example's (RULE_EXAMPLE_FAILED, kept on save). No imports from the handlers, so user-packs.ts can use it.
 */

type Diagnostic = Schemas['RuleDiagnosticDto']
type TestResult = Schemas['PackRuleTestResultDto']

const fn = (name: string, group: string, signature: string, returns: string, description: string, example: string, exampleResult: string, params: [string, string, string, boolean?][]): Schemas['FormulaFunctionDto'] => ({
  name,
  group,
  signature,
  returns,
  description,
  example,
  exampleResult,
  parameters: params.map(([n, type, d, optional]) => ({ name: n, type, description: d, optional: optional ?? false })),
})
const param = (name: string, type: string, required: boolean, perItem: boolean, description: string) => ({ name, type, required, perItem, description })
const over = param('over', 'formula', true, false, 'The list to check item by item (null is an empty list).')
const as = param('as', 'name', true, false, 'The name of the item inside the per-item formulas.')
const where = param('where', 'formula', false, true, 'Only items for which this is true are checked.')

/** A slice of the engine's catalogue (CheckKinds, FormulaCatalogue), in its shape and words. */
export const mockRuleCatalogue: Schemas['RuleCatalogueDto'] = {
  commonCheckKeys: ['kind', 'id', 'when', 'message'],
  checkKinds: [
    { name: 'require', parameters: [param('that', 'formula', true, false, 'The condition that must be true.')], findingWhen: "'that' isn't true", messageValues: [], example: "{ id: R1, kind: require, that: 'size(plan.items) > 0', message: \"the plan has no items\" }", exampleFinding: 'R1: the plan has no items' },
    { name: 'each', parameters: [over, as, where, param('that', 'formula', true, true, 'The condition each item must meet.')], findingWhen: "for an item passing 'where', 'that' isn't true", messageValues: ['path'], example: "{ id: S1, kind: each, over: script.lines, as: l, where: 'l.kind == \"claim\"', that: 'size(l.factIds) > 0', message: \"{path} is a claim with no fact\" }", exampleFinding: 'S1: lines[1] is a claim with no fact' },
    { name: 'references', parameters: [{ ...over, required: false }, { ...as, required: false }, where, param('ids', 'formula', true, true, 'The ids to check (a list).'), param('in', 'formula', true, true, 'The valid ids (a list).')], findingWhen: "an id isn't in the valid list (one finding per missing id)", messageValues: ['path', 'id'], example: "{ id: S2, kind: references, over: script.lines, as: l, ids: l.factIds, in: 'notes.facts.map(f, f.id)', message: \"{path} cites {id}\" }", exampleFinding: 'S2: lines[0] cites f9' },
    // FR-619 (1.1.0, D-1.1.0-34): `as_written` quotes the number as written.
    { name: 'numbers_grounded', parameters: [param('text', 'formula', true, false, 'The text whose numbers must appear in the sources.'), param('sources', 'formula', true, false, 'The numbers the text may use (a list).'), param('as_written', 'flag', false, false, "{value} is the number as written, with its currency symbol and suffix ('45%', '£1.2m'), not its digits alone.")], findingWhen: "a number in the text isn't in the sources", messageValues: ['value'], example: '{ id: N1, kind: numbers_grounded, text: letter.body, sources: cv.numbers, as_written: true, message: "{value} isn\'t in the CV" }', exampleFinding: "N1: 45% isn't in the CV" },
    { name: 'length', parameters: [param('value', 'formula', true, false, 'The text or list to measure.'), param('unit', 'unit', true, false, 'characters, words or items.'), param('min', 'formula', false, false, 'The least length.'), param('max', 'formula', false, false, 'The most length.')], findingWhen: 'the length is outside the range', messageValues: ['length', 'min', 'max'], example: '{ id: L1, kind: length, value: script.title, unit: characters, max: 60, message: "the title is {length} characters" }', exampleFinding: 'L1: the title is 72 characters' },
  ],
  functions: [
    fn('round', 'Numbers', 'round(x, places)', 'number', 'Rounds half away from zero (2.5 → 3, −2.5 → −3).', 'round(0.125, 2)', '0.13', [['x', 'number', 'The number.'], ['places', 'number', 'Decimal places, 0 to 28 (0 when left out).', true]]),
    fn('sum', 'Numbers', 'sum(list)', 'number', 'The sum of a list of numbers.', 'sum([1, 2, 3])', '6', [['list', 'list', 'A list of numbers.']]),
    fn('size', 'Lists and maps', 'size(value)', 'number', 'The number of items, entries or characters; 0 for null.', 'size([1, 2, 3])', '3', [['value', 'list, map or string', 'The value; null counts as empty.']]),
    fn('first', 'Lists and maps', 'first(list)', 'any', 'The first item, or null for an empty list.', 'first([4, 5])', '4', [['list', 'list', 'The list; null counts as empty.']]),
    // FR-619 (1.1.0, §4.130): the functions the remaining official checks need.
    fn('group_by', 'Lists and maps', 'group_by(list, key)', 'map', 'The items grouped by the value of one of their keys, in first-seen order.', 'group_by([{k:"a"},{k:"b"},{k:"a"}], "k")', '{"a":[…],"b":[…]}', [['list', 'list', 'A list of maps.'], ['key', 'string', 'The key to group by.']]),
    fn('equals_ignore_case', 'Text', 'equals_ignore_case(a, b)', 'boolean', 'Whether two texts are equal ignoring case (ordinal).', 'equals_ignore_case("Straße", "STRASSE")', 'false', [['a', 'string', 'A text.'], ['b', 'string', 'Another text.']]),
    fn('week_start', 'Dates', 'week_start(date)', 'string', 'The Monday of the date’s week.', 'week_start("2026-12-16")', '"2026-12-14"', [['date', 'string', 'A date, yyyy-MM-dd.']]),
    fn('lower', 'Text', 'lower(text)', 'string', 'The text in lower case.', 'lower("AbC")', '"abc"', [['text', 'string', 'The text; null reads as empty.']]),
  ],
  macros: [
    fn('all', 'Macros', 'list.all(x, condition)', 'boolean', 'Whether the condition is true for every item (true for an empty list).', '[1, 2, 3].all(x, x > 0)', 'true', [['list', 'list', 'The list to go through.'], ['x', 'name', 'The name each item has inside the condition.'], ['condition', 'boolean', 'Evaluated once per item.']]),
    fn('filter', 'Macros', 'list.filter(x, condition)', 'list', 'The items for which the condition is true, in order.', '[1, 2, 3].filter(x, x > 1)', '[2,3]', [['list', 'list', 'The list to go through.'], ['x', 'name', 'The name each item has.'], ['condition', 'boolean', 'Evaluated once per item.']]),
    fn('map', 'Macros', 'list.map(x, expression)', 'list', "The expression's value for each item, in order.", '[1, 2, 3].map(x, x * 10)', '[10,20,30]', [['list', 'list', 'The list to go through.'], ['x', 'name', 'The name each item has.'], ['expression', 'any', 'Evaluated once per item.']]),
  ],
}

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

/** A formula's first problem: an unmatched bracket or quote (FORMULA_SYNTAX), or a function not in the catalogue. */
function formulaProblem(formula: string): { code: string; position: number; message: string } | null {
  const stack: number[] = []
  let quote: string | null = null
  for (let i = 0; i < formula.length; i++) {
    const c = formula.charAt(i)
    if (quote) {
      if (c === quote) quote = null
    } else if (c === '"' || c === "'") quote = c
    else if (c === '(' || c === '[') stack.push(i)
    else if ((c === ')' || c === ']') && stack.pop() === undefined) return { code: 'FORMULA_SYNTAX', position: i, message: `Unexpected '${c}'.` }
  }
  const open = stack.pop()
  if (quote || open !== undefined) {
    return { code: 'FORMULA_SYNTAX', position: quote ? formula.length : (open ?? 0), message: quote ? 'The text has no closing quote.' : 'This bracket is never closed.' }
  }
  for (const m of formula.matchAll(/(^|[^.\w])([a-z_][a-z0-9_]*)\(/gi)) {
    const name = m[2] ?? ''
    if (!mockRuleCatalogue.functions.some((f) => f.name === name)) {
      return { code: 'FORMULA_UNKNOWN_NAME', position: (m.index) + (m[1] ?? '').length, message: `'${name}' isn't a function in the catalogue.` }
    }
  }
  return null
}

/** The definition's own problems (RuleValidation without the examples). */
function definitionDiagnostics(definition: Record<string, unknown>, type: string): Diagnostic[] {
  const out: Diagnostic[] = []
  // FR-618: a template rule's format and template.
  if (type === 'render') {
    return renderDiagnostics(definition)
  }
  // RuleParser: compute and fetch rules (M95) aren't read yet.
  if (type !== 'check') {
    out.push({ code: 'DEF_PARSE', path: 'type', message: `'${type}' rules aren't supported yet; only 'check' rules run.`, position: null })
  }
  if (definition.inputs !== undefined && !isRecord(definition.inputs)) {
    out.push({ code: 'DEF_PARSE', path: 'inputs', message: 'The inputs are a mapping of name to source.', position: null })
  }
  const checks = Array.isArray(definition.checks) ? definition.checks : []
  checks.forEach((check, i) => {
    const kind = isRecord(check) ? mockRuleCatalogue.checkKinds.find((k) => k.name === check.kind) : undefined
    if (!isRecord(check) || !kind) {
      out.push({ code: 'DEF_PARSE', path: `checks[${String(i)}].kind`, message: `'${String(isRecord(check) ? check.kind : check)}' isn't a check kind.`, position: null })
      return
    }
    for (const p of kind.parameters.filter((x) => x.type === 'formula').map((x) => x.name).concat('when')) {
      const value = check[p]
      const problem = typeof value === 'string' ? formulaProblem(value) : null
      if (problem) out.push({ ...problem, path: `checks[${String(i)}].${p}` })
    }
  })
  return out
}

/** A rule's run on some inputs (by `userPacksDb.ruleRuns`): the default trace has each check's formulas, all true. */
export function runRule(key: string, definition: unknown, inputs: unknown, type = 'check'): TestResult {
  if (type === 'render' && isRecord(definition)) {
    return { ...runRender(key, definition, inputs), ...userPacksDb.ruleRuns[key]?.(inputs, definition) }
  }
  const checks = isRecord(definition) && Array.isArray(definition.checks) ? definition.checks.filter(isRecord) : []
  const trace = checks.flatMap((c, i) =>
    Object.entries(c)
      .filter(([k, v]) => typeof v === 'string' && !['id', 'kind', 'message', 'as', 'unit'].includes(k))
      .map(([k, v]) => ({ path: `checks[${String(i)}].${k}`, item: null, formula: String(v), value: true, truncated: false, error: null })),
  )
  const base: TestResult = { diagnostics: [], findings: [], output: null, trace, error: null, limitHit: false, steps: trace.length * 3, expected: null, passed: true }
  const run = { ...base, ...userPacksDb.ruleRuns[key]?.(inputs, definition) }
  return { ...run, passed: run.findings.length === 0 }
}

const sameList = (a: readonly string[], b: readonly string[]) => a.length === b.length && a.every((x, i) => x === b[i])

/** FR-514: the rule's diagnostics: the definition's, then each example whose findings differ (RULE_EXAMPLE_FAILED). */
export function ruleDiagnostics(rule: Pick<MockRule, 'key' | 'type' | 'definition' | 'examples'>): Diagnostic[] {
  const own = isRecord(rule.definition) ? definitionDiagnostics(rule.definition, rule.type) : [{ code: 'DEF_PARSE', path: '$', message: 'The definition is a JSON object.', position: null }]
  if (own.length > 0) {
    return own
  }
  const examples = Array.isArray(rule.examples) ? rule.examples.filter(isRecord) : []
  return examples.flatMap((e) => {
    const expected = Array.isArray(e.findings) ? e.findings.map(String) : []
    const found = runRule(rule.key, rule.definition, e.inputs, rule.type).findings
    const name = String(e.name)
    return sameList(found, expected)
      ? []
      : [{ code: 'RULE_EXAMPLE_FAILED', path: `examples.${name}`, message: `Example '${name}' expects ${JSON.stringify(expected)} but the rule finds ${JSON.stringify(found)}.`, position: null }]
  })
}

/** What a save refuses: field errors (VALIDATION), or a LIMIT_EXCEEDED reason. A failing example is kept. */
export function checkRuleBody(body: Record<string, unknown>): { errors: Record<string, string[]> } | { limit: string } {
  const errors: Record<string, string[]> = {}
  if (!['check', 'compute', 'fetch', 'render'].includes(String(body.type))) {
    errors.type = ['The type is check, compute, fetch or render.']
  }
  if (!isRecord(body.definition)) {
    errors.definition = ['The definition is a JSON object: { inputs, checks }.']
    return { errors }
  }
  if (body.examples !== null && body.examples !== undefined && !Array.isArray(body.examples)) {
    errors.examples = ['The examples are a JSON list: [{ name, inputs, findings }].']
    return { errors }
  }
  const checks = Array.isArray(body.definition.checks) ? body.definition.checks.length : 0
  const examples = Array.isArray(body.examples) ? body.examples : []
  if (checks > 20) {
    return { limit: 'rule_checks' }
  }
  if (examples.length > 20 || JSON.stringify(examples).length > 256 * 1024) {
    return { limit: 'rule_examples' }
  }
  for (const d of definitionDiagnostics(body.definition, String(body.type))) {
    const field = d.path === '$' ? 'definition' : `definition.${d.path}`
    errors[field] = [...(errors[field] ?? []), d.position !== null ? `${d.code} (at ${String(d.position)}): ${d.message}` : `${d.code}: ${d.message}`]
  }
  return { errors }
}

/** FR-467, FR-514: each rule's problem count, in key order. */
export const rulesReadiness = (pack: StoredUserPack): Schemas['RuleReadinessDto'][] =>
  [...pack.rules].sort((x, y) => x.key.localeCompare(y.key)).map((r) => ({ key: r.key, title: r.title, errors: ruleDiagnostics(r).length }))

/**
 * FR-514, as UserPackRuns.Invalid: a draft run is refused while any rule has a problem. The details are each problem as
 * `CODE at rules.<key>:<path>: message`; when only rules block it, the title names them.
 */
export function rulesBlockingRun(pack: StoredUserPack): { title: string; details: string[] } | null {
  const problems = [...pack.rules]
    .sort((x, y) => x.key.localeCompare(y.key))
    .flatMap((r) => ruleDiagnostics(r).map((d) => ({ rule: r.key, ...d })))
  if (problems.length === 0) {
    return null
  }
  const names = [...new Set(problems.map((p) => p.rule))]
  const named = names.length === 1 ? `Rule '${names[0] ?? ''}'` : `Rules ${names.map((n) => `'${n}'`).join(', ')}`
  const title = problems.every((p) => p.code === 'RULE_EXAMPLE_FAILED')
    ? `${named}: examples fail. Fix the rule or its examples first.`
    : `${named}: the definition has problems. Fix it first.`
  const details = problems.map((p) => `${p.code} at rules.${p.rule}:${p.path}${p.position !== null ? ` (at ${String(p.position)})` : ''}: ${p.message}`)
  return { title, details }
}

/** FR-462, FR-513: a `rules/<key>.rule.yaml` upload (read loosely: its `type` and `title`; the definition starts empty). */
export function readRuleFile(key: string, text: string): MockRule {
  const type = (/^type:\s*"?(\w+)/m.exec(text)?.[1] ?? 'check') as MockRule['type']
  const title = /^title:\s*"?([^"\n]+)"?/m.exec(text)?.[1]?.trim() ?? key
  return { key, type, title, definition: { inputs: {}, checks: [] }, examples: [], version: 0 }
}
