import type { Schemas } from '../../api/client'

/**
 * FR-618 (1.1.0, §4.129): a small mock of the template rules (RuleTemplateParser, RenderRuleEvaluator): enough of the
 * language for the Rules page's tests. `{{ name.path }}` inserts a value (a list or map is RENDER_FAILED), `{{#if x}}`
 * … `{{else}}` … `{{/if}}` and `{{#each xs as x}}` … `{{/each}}` build sections, a block not closed is FORMULA_SYNTAX at
 * its tag, a template over 60,000 characters is FORMULA_LIMIT. In Markdown, inserted text has `*`, `_`, `<` and `>`
 * escaped. Formulas aren't evaluated beyond names and dotted paths.
 */

type Diagnostic = Schemas['RuleDiagnosticDto']
type TestResult = Schemas['PackRuleTestResultDto']

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

const TAG = /\{\{\s*([#/]?)(\w+)?([^}]*)\}\}/g

/** The definition's template problems, at `template` with their offset; `format` and `template` are required. */
export function renderDiagnostics(definition: Record<string, unknown>): Diagnostic[] {
  const out: Diagnostic[] = []
  if (definition.format !== 'markdown' && definition.format !== 'text') {
    out.push({ code: 'DEF_PARSE', path: 'format', message: "'format' is required: markdown or text.", position: null })
  }
  const template = definition.template
  if (typeof template !== 'string' || template === '') {
    out.push({ code: 'DEF_PARSE', path: 'template', message: "'template' is required: the document's text with {{ formula }}, {{#if}} and {{#each}} tags.", position: null })
    return out
  }
  if (template.length > 60_000) {
    out.push({ code: 'FORMULA_LIMIT', path: 'template', message: `The template is ${String(template.length)} characters; at most 60000.`, position: 60_000 })
    return out
  }
  const open: { name: string; at: number }[] = []
  for (const m of template.matchAll(TAG)) {
    const [, sigil, name] = m
    if (sigil === '#') open.push({ name: name ?? '', at: m.index })
    else if (sigil === '/') {
      const top = open.pop()
      if (top?.name !== name) {
        out.push({ code: 'FORMULA_SYNTAX', path: 'template', message: `{{/${name ?? ''}}} closes nothing open.`, position: m.index })
        return out
      }
    }
  }
  const unclosed = open.pop()
  if (unclosed) {
    out.push({ code: 'FORMULA_SYNTAX', path: 'template', message: `The {{#${unclosed.name}}} block is never closed.`, position: unclosed.at })
  }
  return out
}

class RenderFailed extends Error {}

const valueAt = (scope: Record<string, unknown>, path: string): unknown =>
  path
    .trim()
    .split('.')
    .reduce<unknown>((v, k) => (isRecord(v) ? v[k] : undefined), scope)

const escapeMarkdown = (text: string) => text.replace(/[\\*_`[\]#]/g, (c) => `\\${c}`).replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/\r?\n/g, ' ')

function fill(template: string, scope: Record<string, unknown>, markdown: boolean): string {
  let out = ''
  let i = 0
  while (i < template.length) {
    const start = template.indexOf('{{', i)
    if (start < 0) {
      out += template.slice(i)
      break
    }
    out += template.slice(i, start)
    const end = template.indexOf('}}', start)
    const tag = template.slice(start + 2, end).trim()
    i = end + 2
    const block = /^#(if|each)\s+(.+?)(?:\s+as\s+(\w+))?$/.exec(tag)
    if (!block) {
      const md = /^md\((.+)\)$/.exec(tag)
      const value = valueAt(scope, md ? (md[1] ?? '') : tag)
      if (Array.isArray(value) || isRecord(value)) throw new RenderFailed(`'${tag}' is a ${Array.isArray(value) ? 'list' : 'map'}, which a template can't insert.`)
      const text = value === null || value === undefined ? '' : typeof value === 'string' ? value : JSON.stringify(value)
      out += markdown && !md ? escapeMarkdown(text) : text
      continue
    }
    // The block's body runs to its matching close tag, with an optional {{else}} at its own depth.
    const kind = block[1] ?? ''
    let depth = 1
    let elseAt = -1
    let closeAt = template.length
    let after = template.length
    for (const m of template.slice(i).matchAll(TAG)) {
      const at = i + m.index
      if (m[1] === '#') depth++
      else if (m[1] === '/') depth--
      else if (m[2] === 'else' && depth === 1) elseAt = at
      if (depth === 0) {
        closeAt = at
        after = at + m[0].length
        break
      }
    }
    const body = template.slice(i, elseAt >= 0 ? elseAt : closeAt)
    const otherwise = elseAt >= 0 ? template.slice(template.indexOf('}}', elseAt) + 2, closeAt) : ''
    const value = valueAt(scope, block[2] ?? '')
    if (kind === 'if') {
      out += fill(value === true || (value !== false && value !== null && value !== undefined && value !== '' && value !== 0) ? body : otherwise, scope, markdown)
    } else {
      const items: unknown[] = Array.isArray(value) ? (value as unknown[]) : []
      out += items.length === 0 ? fill(otherwise, scope, markdown) : items.map((item, n) => fill(body, { ...scope, [block[3] ?? 'item']: item, [`${block[3] ?? 'item'}_index`]: n }, markdown)).join('')
    }
    i = after
  }
  return out
}

/** A block tag alone on its line leaves no blank line (§4.129). */
const tidy = (template: string) => template.replace(/^[ \t]*(\{\{\s*(?:[#/][^}]*|else)\s*\}\})[ \t]*\r?\n/gm, '$1')

/** The rule's document for some inputs, as the tester returns it: `output` a string, or one RENDER_FAILED finding. */
export function runRender(key: string, definition: Record<string, unknown>, inputs: unknown): TestResult {
  const base: TestResult = { diagnostics: [], findings: [], output: null, trace: [], error: null, limitHit: false, steps: 1, expected: null, passed: true }
  try {
    const text = fill(tidy(String(definition.template)), isRecord(inputs) ? inputs : {}, definition.format !== 'text')
    return { ...base, output: text, steps: text.length + 1 }
  } catch (e) {
    const message = e instanceof Error ? e.message : 'The template couldn’t be filled in.'
    return { ...base, findings: [`${key}: RENDER_FAILED: ${message}`], error: { code: 'FORMULA_EVAL', message, position: null }, passed: false }
  }
}
