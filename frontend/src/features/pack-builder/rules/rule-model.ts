import type { Schemas } from '../../../api/client'

/**
 * FR-513, FR-514, FR-520 (1.0.0 M94): the Rules editor's pure parts. A rule's definition is edited as JSON text
 * (`{ inputs, checks }`, as the API stores it), so a diagnostic's path (`checks[0].that`) and position (a character offset
 * in that formula) are found in the text here; the completion context says what the caret is in (a check's kind, a key,
 * a formula name, or a list macro after `.`); and the examples editor's rows are read back into `[{ name, inputs,
 * findings }]`.
 */

export type RuleDiagnostic = Schemas['RuleDiagnosticDto']
export type RuleCatalogue = Schemas['RuleCatalogueDto']
export type CheckKind = Schemas['CheckKindDto']
export type FormulaFunction = Schemas['FormulaFunctionDto']

/** §4.119, §4.105: at most 20 checks and 20 examples per rule. */
export const MAX_EXAMPLES = 20

/** A new rule's definition: one input and one check, to edit from. */
export const starterDefinition = {
  inputs: { doc: 'output' },
  checks: [{ id: 'R1', kind: 'require', that: 'size(doc) > 0', message: 'the output is empty' }],
}

export const formatJson = (value: unknown) => JSON.stringify(value, null, 2)

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

/** The definition text as a JSON object, or the problem to show under the field. */
export function parseDefinition(text: string): { value: Record<string, unknown> } | { problem: string } {
  try {
    const value: unknown = JSON.parse(text)
    return isRecord(value) ? { value } : { problem: 'The definition is a JSON object: { "inputs": …, "checks": […] }.' }
  } catch (e) {
    return { problem: `The definition isn't valid JSON: ${e instanceof Error ? e.message : 'check its brackets, quotes and commas'}.` }
  }
}

/** The input names the definition declares (`inputs: { name: source }`), for completion; none while it doesn't parse. */
export function inputNamesOf(text: string): string[] {
  const parsed = parseDefinition(text)
  return 'value' in parsed && isRecord(parsed.value.inputs) ? Object.keys(parsed.value.inputs) : []
}

/** A rule path (`checks[0].that`, `inputs.notes`, `$`) as its keys and indexes. */
export function pathSegments(path: string): (string | number)[] {
  if (path === '$' || path === '') {
    return []
  }
  const out: (string | number)[] = []
  for (const match of path.replace(/^\$\.?/, '').matchAll(/([^.[\]]+)|\[(\d+)\]/g)) {
    out.push(match[2] !== undefined ? Number(match[2]) : (match[1] ?? ''))
  }
  return out
}

/** Where a value is in JSON text: `start`–`end` (a string's span includes its quotes). */
export interface Span {
  start: number
  end: number
}

/**
 * The span of the value at `path` in JSON `text` (the whole text for `$`), or null when the text doesn't parse up to it
 * or has no such value. A small scanner: it only needs to find spans, not build values.
 */
export function locatePath(text: string, path: string): Span | null {
  const target = pathSegments(path)
  let i = 0
  const ws = () => {
    while (i < text.length && /\s/.test(text.charAt(i))) i++
  }
  const scanString = (): string | null => {
    if (text.charAt(i) !== '"') return null
    const start = i
    i++
    while (i < text.length && text.charAt(i) !== '"') i += text.charAt(i) === '\\' ? 2 : 1
    if (i >= text.length) return null
    i++
    try {
      return JSON.parse(text.slice(start, i)) as string
    } catch {
      return null
    }
  }
  // Returns the span of `path` within the value at i, or undefined when it isn't there; null on a syntax problem.
  const value = (depth: number, onPath: boolean): Span | null | undefined => {
    ws()
    const start = i
    const here = onPath && depth === target.length
    const c = text.charAt(i)
    let found: Span | null | undefined
    if (c === '{') {
      i++
      ws()
      if (text.charAt(i) === '}') i++
      else
        for (;;) {
          ws()
          const key = scanString()
          if (key === null) return null
          ws()
          if (text.charAt(i) !== ':') return null
          i++
          const inner = value(depth + 1, onPath && !here && target[depth] === key)
          if (inner === null) return null
          found ??= inner
          ws()
          if (text.charAt(i) === ',') i++
          else if (text.charAt(i) === '}') {
            i++
            break
          } else return null
        }
    } else if (c === '[') {
      i++
      ws()
      if (text.charAt(i) === ']') i++
      else
        for (let index = 0; ; index++) {
          const inner = value(depth + 1, onPath && !here && target[depth] === index)
          if (inner === null) return null
          found ??= inner
          ws()
          if (text.charAt(i) === ',') i++
          else if (text.charAt(i) === ']') {
            i++
            break
          } else return null
        }
    } else if (c === '"') {
      if (scanString() === null) return null
    } else {
      const m = /^(?:-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?|true|false|null)/.exec(text.slice(i))
      if (!m) return null
      i += m[0].length
    }
    return here ? { start, end: i } : found
  }
  const span = value(0, true)
  return span ?? null
}

/**
 * The text offset of character `position` of the JSON string at `span` (escapes such as `\"` count as one character of
 * the formula), so the caret can be put where a formula problem is.
 */
export function offsetInString(text: string, span: Span, position: number): number {
  let i = span.start + 1
  for (let n = 0; n < position && i < span.end - 1; n++) {
    if (text.charAt(i) === '\\') {
      i += text.charAt(i + 1) === 'u' ? 6 : 2
    } else {
      i += 1
    }
  }
  return Math.min(i, Math.max(span.start, span.end - 1))
}

/** The formula at `path` in the definition text (a JSON string value), or null. */
export function formulaAt(text: string, path: string): string | null {
  const span = locatePath(text, path)
  if (!span || text.charAt(span.start) !== '"') {
    return null
  }
  try {
    return JSON.parse(text.slice(span.start, span.end)) as string
  } catch {
    return null
  }
}

/**
 * A refused save's field error as a rule diagnostic: the API lists each definition problem under its field
 * (`definition.checks[0].that`) and each example problem under its own (`examples[1]`, `examples[1].name`) as
 * `CODE (at n): message` (UserPackRules.MessageOf).
 */
export function diagnosticOfField(field: string, message: string): RuleDiagnostic | null {
  const example = field === 'examples' || field.startsWith('examples[') || field.startsWith('examples.')
  if (!example && field !== 'definition' && !field.startsWith('definition.') && !field.startsWith('definition[')) {
    return null
  }
  const m = /^([A-Z][A-Z_]+)(?: \(at (\d+)\))?: ([\s\S]*)$/.exec(message)
  const path = example ? field : field === 'definition' ? '$' : field.slice('definition.'.length)
  return m ? { code: m[1] ?? '', path, position: m[2] !== undefined ? Number(m[2]) : null, message: m[3] ?? '' } : { code: '', path, position: null, message }
}

/** A field error as it reads under the definition: `checks[0].that: message` (the code's copy is in the problem list). */
export function fieldLine(field: string, message: string): string {
  const d = diagnosticOfField(field, message)
  if (!d || d.path.startsWith('examples')) {
    return message
  }
  const at = d.position !== null ? ` (character ${String(d.position + 1)})` : ''
  return d.path === '$' ? `${d.message}${at}` : `${d.path}: ${d.message}${at}`
}

/** What the caret is in, for completion and help. */
export type CompletionKind = 'checkKind' | 'key' | 'macro' | 'name'
export interface CompletionContext {
  kind: CompletionKind
  /** What has been typed of the name. */
  prefix: string
  /** Where the name starts in the text. */
  start: number
}

/**
 * The completion context at `caret` in the definition text: inside a `"kind": "…"` value, a check kind; inside a key, a
 * key (the common check keys and the kinds' parameters); inside any other string (a formula), a list macro after `.` or
 * else a function or input name.
 */
export function completionContext(text: string, caret: number): CompletionContext | null {
  let inString = false
  let stringStart = -1
  for (let i = 0; i < caret; i++) {
    const c = text.charAt(i)
    if (inString && c === '\\') {
      i++
    } else if (c === '"') {
      inString = !inString
      stringStart = inString ? i : -1
    }
  }
  if (!inString) {
    return null
  }
  const typed = text.slice(stringStart + 1, caret)
  const before = text.slice(0, stringStart).trimEnd()
  if (/"kind"\s*:$/.test(before)) {
    return /^[a-z_]*$/.test(typed) ? { kind: 'checkKind', prefix: typed, start: stringStart + 1 } : null
  }
  if (before.endsWith('{') || before.endsWith(',')) {
    return /^[a-z_]*$/.test(typed) ? { kind: 'key', prefix: typed, start: stringStart + 1 } : null
  }
  const macro = /(?:[A-Za-z0-9_)\]])\.([a-z_]*)$/.exec(typed)
  if (macro) {
    const prefix = macro[1] ?? ''
    return { kind: 'macro', prefix, start: caret - prefix.length }
  }
  const name = /(?:^|[^A-Za-z0-9_.])([A-Za-z_][A-Za-z0-9_]*)$/.exec(typed)
  if (name) {
    const prefix = name[1] ?? ''
    return { kind: 'name', prefix, start: caret - prefix.length }
  }
  return { kind: 'name', prefix: '', start: caret }
}

/** The whole word around the caret (for help on what is already written). */
export function wordAt(text: string, caret: number): string {
  let start = caret
  let end = caret
  while (start > 0 && /[A-Za-z0-9_]/.test(text.charAt(start - 1))) start--
  while (end < text.length && /[A-Za-z0-9_]/.test(text.charAt(end))) end++
  return text.slice(start, end)
}

/** One completion: what is inserted, what it is, and the catalogue entry its help comes from. */
export type Suggestion =
  | { name: string; kind: 'function' | 'macro'; insert: string; entry: FormulaFunction }
  | { name: string; kind: 'check kind'; insert: string; entry: CheckKind }
  | { name: string; kind: 'key' | 'input'; insert: string; detail: string }

const MAX_SUGGESTIONS = 8

/**
 * The suggestions for a context, by prefix (at most 8). An empty prefix suggests only when asked (Ctrl+Space). FR-619:
 * `keys` are the rule type's own definition keys (input sources, data source and computation fields) with their help.
 */
export function suggestionsFor(
  ctx: CompletionContext,
  catalogue: RuleCatalogue,
  inputs: readonly string[],
  asked: boolean,
  keys: readonly (readonly [string, string])[] = [],
): Suggestion[] {
  if (ctx.prefix === '' && !asked && ctx.kind !== 'macro') {
    return []
  }
  const starts = (name: string) => name.startsWith(ctx.prefix) && name !== ctx.prefix
  let all: Suggestion[]
  switch (ctx.kind) {
    case 'checkKind':
      all = catalogue.checkKinds.map((k) => ({ name: k.name, kind: 'check kind' as const, insert: k.name, entry: k }))
      break
    case 'key': {
      const params = new Map<string, string>()
      for (const k of catalogue.commonCheckKeys) params.set(k, 'Every check')
      for (const kind of catalogue.checkKinds) {
        for (const p of kind.parameters) {
          if (!params.has(p.name)) params.set(p.name, p.description)
        }
      }
      params.set('inputs', 'The rule’s named inputs')
      params.set('checks', 'The rule’s checks, in order')
      for (const [name, detail] of keys) {
        if (!params.has(name)) params.set(name, detail)
      }
      all = [...params].map(([name, detail]) => ({ name, kind: 'key' as const, insert: name, detail }))
      break
    }
    case 'macro':
      all = catalogue.macros.map((m) => ({ name: m.name, kind: 'macro' as const, insert: `${m.name}(`, entry: m }))
      break
    case 'name':
      all = [
        ...inputs.map((name) => ({ name, kind: 'input' as const, insert: name, detail: 'An input of this rule' })),
        ...catalogue.functions.map((f) => ({ name: f.name, kind: 'function' as const, insert: `${f.name}(`, entry: f })),
      ]
      break
  }
  return all.filter((s) => starts(s.name)).slice(0, MAX_SUGGESTIONS)
}

/** Help for a word: the check kind it names (in a `kind` value) or else the function or macro, by name. */
export function helpEntry(catalogue: RuleCatalogue, word: string, ctx: CompletionContext | null): Suggestion | null {
  if (word === '') {
    return null
  }
  const kind = catalogue.checkKinds.find((k) => k.name === word)
  if (kind && (ctx?.kind === 'checkKind' || !catalogue.functions.some((f) => f.name === word))) {
    return { name: kind.name, kind: 'check kind', insert: kind.name, entry: kind }
  }
  const macro = ctx?.kind === 'macro' ? catalogue.macros.find((m) => m.name === word) : undefined
  if (macro) {
    return { name: macro.name, kind: 'macro', insert: macro.name, entry: macro }
  }
  const fn = catalogue.functions.find((f) => f.name === word) ?? catalogue.macros.find((m) => m.name === word)
  if (fn) {
    return { name: fn.name, kind: catalogue.functions.includes(fn) ? 'function' : 'macro', insert: fn.name, entry: fn }
  }
  return null
}

/** A new check of `kind` with its required parameters to fill in (FR-520: "Add this check" from the catalogue). */
export function checkSkeleton(kind: CheckKind, existing: number): Record<string, unknown> {
  const check: Record<string, unknown> = { id: `C${String(existing + 1)}`, kind: kind.name }
  for (const p of kind.parameters.filter((x) => x.required)) {
    check[p.name] = p.type === 'flag' ? false : p.type === 'unit' ? 'characters' : p.type === 'name' ? 'item' : ''
  }
  check.message = ''
  return check
}

/** The definition text with `check` added to its checks, or null when the text doesn't parse. */
export function withCheck(text: string, kind: CheckKind): string | null {
  const parsed = parseDefinition(text)
  if (!('value' in parsed)) {
    return null
  }
  const checks: unknown[] = Array.isArray(parsed.value.checks) ? (parsed.value.checks as unknown[]) : []
  return formatJson({ ...parsed.value, checks: [...checks, checkSkeleton(kind, checks.length)] })
}

/** One example as the editor holds it: inputs as JSON text and the expected findings one per line. */
export interface ExampleRow {
  id: string
  name: string
  inputs: string
  findings: string
  /** Keys the editor doesn't edit (an expected `output`), saved back unchanged. */
  extra: Record<string, unknown>
}

let rowSeq = 0
export const newRowId = () => `example-${String(++rowSeq)}`

/** An example row's problems, per field. */
export interface RowProblems {
  name?: string
  inputs?: string
}

/**
 * The example row a refused save's `examples[n]` / `examples[n].name` field is about (RuleValidation.ParseExamples), with
 * the field it belongs to: a name problem under the name, a malformed example under its inputs.
 */
export function exampleFieldOf(path: string): { index: number; field: keyof RowProblems } | null {
  const m = /^examples\[(\d+)\](\.name)?/.exec(path)
  return m ? { index: Number(m[1]), field: m[2] ? 'name' : 'inputs' } : null
}

/** The stored examples (`[{ name, inputs, findings }]`) as editor rows. */
export function exampleRows(examples: unknown): ExampleRow[] {
  return (Array.isArray(examples) ? examples : []).filter(isRecord).map((e) => {
    const { name, inputs, findings, ...extra } = e
    return {
      id: newRowId(),
      name: typeof name === 'string' ? name : '',
      inputs: formatJson(sortedDeep(inputs ?? {})),
      findings: Array.isArray(findings) ? findings.filter((f) => typeof f === 'string').join('\n') : '',
      extra,
    }
  })
}

/** The rows as the API's examples, or each row's problem (by row id). */
export function examplesOf(rows: readonly ExampleRow[]): { examples: unknown[] } | { problems: Map<string, RowProblems> } {
  const problems = new Map<string, RowProblems>()
  const examples: unknown[] = []
  const seen = new Set<string>()
  for (const row of rows) {
    const name = row.name.trim()
    let inputs: unknown
    try {
      inputs = JSON.parse(row.inputs)
    } catch {
      inputs = undefined
    }
    const problem: RowProblems = {}
    if (name === '') problem.name = 'Give the example a name.'
    else if (seen.has(name)) problem.name = 'Another example has this name.'
    if (!isRecord(inputs)) problem.inputs = 'The inputs are a JSON object by input name, such as { "doc": "…" }.'
    if (problem.name !== undefined || problem.inputs !== undefined) problems.set(row.id, problem)
    seen.add(name)
    const findings = row.findings
      .split('\n')
      .map((f) => f.trim())
      .filter((f) => f !== '')
    examples.push({ ...row.extra, name, inputs, findings })
  }
  return problems.size > 0 ? { problems } : { examples }
}

const byName = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0)

/** Any other mapping with its keys by name (RuleFiles: storage order is the database's, not the author's). */
function sortedDeep(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(sortedDeep)
  if (!isRecord(value)) return value
  return Object.fromEntries(Object.keys(value).sort(byName).map((k) => [k, sortedDeep(value[k])]))
}

/** A check's keys: `id`, `kind`, `when`, the kind's parameters in catalogue order, `message`, then the rest by name. */
function orderedCheck(check: unknown, catalogue: RuleCatalogue | undefined): unknown {
  if (!isRecord(check)) return sortedDeep(check)
  const params = catalogue?.checkKinds.find((k) => k.name === check.kind)?.parameters.map((p) => p.name) ?? []
  const rank = (name: string) => {
    if (name === 'id') return 0
    if (name === 'kind') return 1
    if (name === 'when') return 2
    if (name === 'message') return 1000
    const i = params.indexOf(name)
    return i >= 0 ? 3 + i : 2000
  }
  const keys = Object.keys(check).sort((a, b) => rank(a) - rank(b) || byName(a, b))
  return Object.fromEntries(keys.map((k) => [k, sortedDeep(check[k])]))
}

/**
 * FR-513: a stored definition laid out as RuleFiles writes a rule file: `inputs`, `checks`, then the rest by name; each
 * check as `orderedCheck`; any other mapping by name. The API returns `jsonb`, whose key order isn't the author's.
 */
export function orderDefinition(definition: unknown, catalogue: RuleCatalogue | undefined): unknown {
  if (!isRecord(definition)) return definition
  const rank = (name: string) => (name === 'inputs' ? 0 : name === 'checks' ? 1 : 2)
  const keys = Object.keys(definition).sort((a, b) => rank(a) - rank(b) || byName(a, b))
  return Object.fromEntries(
    keys.map((k) => {
      const v = definition[k]
      return [k, k === 'checks' && Array.isArray(v) ? v.map((c) => orderedCheck(c, catalogue)) : sortedDeep(v)]
    }),
  )
}

/** An example's keys: `name`, `inputs`, `findings`, then the rest by name (RuleFiles). */
export function orderExample(example: Record<string, unknown>): Record<string, unknown> {
  const rank = (name: string) => (name === 'name' ? 0 : name === 'inputs' ? 1 : name === 'findings' ? 2 : 3)
  const keys = Object.keys(example).sort((a, b) => rank(a) - rank(b) || byName(a, b))
  return Object.fromEntries(keys.map((k) => [k, k === 'name' || k === 'findings' ? example[k] : sortedDeep(example[k])]))
}
