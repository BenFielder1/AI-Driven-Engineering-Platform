import { formatJson, parseDefinition, type CompletionContext, type FormulaFunction, type RuleCatalogue } from './rule-model'

/**
 * FR-618 (1.1.0, §4.129): a template (`render`) rule's pure parts. Its definition is `{ inputs?, let?, format, template }`.
 * The editor shows `format` as a choice and `template` as its own text (written as is, not as an escaped JSON string),
 * and the rest (`inputs`, `let`) as JSON, as the other rule types; they are joined back into one definition to save or
 * preview.
 */

export const renderFormats = ['markdown', 'text'] as const
export type RenderFormat = (typeof renderFormats)[number]
export const renderFormatLabels: Record<RenderFormat, string> = { markdown: 'Markdown', text: 'Text' }

/** §4.129: a template is at most 60,000 characters. */
export const TEMPLATE_MAX = 60_000

/** A new template rule: one artefact input, a heading and a list. */
export const starterRender = {
  inputs: { notes: { artifact: 'notes' } },
  format: 'markdown',
  template: '# {{ notes.title }}\n\n{{#each notes.points as point}}\n- {{ point }}\n{{else}}\nNo points yet.\n{{/each}}\n',
}

/** The template rule as the editor holds it: the format, the template text and the other keys as JSON text. */
export interface RenderParts {
  format: string
  template: string
  rest: string
}

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

/** A stored definition split for the editor: `inputs` and `let` first in the JSON, then any other key by name. */
export function renderParts(definition: unknown): RenderParts {
  const d = isRecord(definition) ? definition : {}
  const { format, template } = d
  const others = Object.fromEntries(Object.entries(d).filter(([k]) => k !== 'format' && k !== 'template'))
  const rank = (k: string) => (k === 'inputs' ? 0 : k === 'let' ? 1 : 2)
  const keys = Object.keys(others).sort((a, b) => rank(a) - rank(b) || (a < b ? -1 : a > b ? 1 : 0))
  return {
    format: typeof format === 'string' ? format : 'markdown',
    template: typeof template === 'string' ? template : '',
    rest: formatJson(Object.fromEntries(keys.map((k) => [k, others[k]]))),
  }
}

/** The parts joined into the definition the API takes, or the problem with the JSON part. */
export function joinRender(parts: RenderParts): { value: Record<string, unknown> } | { problem: string } {
  const parsed = parseDefinition(parts.rest.trim() === '' ? '{}' : parts.rest)
  if ('problem' in parsed) {
    return { problem: parsed.problem.replace('{ "inputs": …, "checks": […] }', '{ "inputs": …, "let": … }') }
  }
  const rest = Object.fromEntries(Object.entries(parsed.value).filter(([k]) => k !== 'format' && k !== 'template'))
  return { value: { ...rest, format: parts.format, template: parts.template } }
}

/** The names a template can use: the inputs, the `let` names (a mapping, or the stored `[{ name, formula }]` list) and each `{{#each … as name}}` with its `name_index`. */
export function templateNames(parts: RenderParts): string[] {
  const parsed = parseDefinition(parts.rest.trim() === '' ? '{}' : parts.rest)
  const names: string[] = []
  if ('value' in parsed) {
    if (isRecord(parsed.value.inputs)) names.push(...Object.keys(parsed.value.inputs))
    const lets = parsed.value.let
    if (isRecord(lets)) names.push(...Object.keys(lets))
    else if (Array.isArray(lets)) names.push(...lets.flatMap((l) => (isRecord(l) && typeof l.name === 'string' ? [l.name] : [])))
  }
  for (const m of parts.template.matchAll(/\{\{\s*#each\b[^}]*?\bas\s+([A-Za-z_][A-Za-z0-9_]*)/g)) {
    const name = m[1] ?? ''
    names.push(name, `${name}_index`)
  }
  return [...new Set(names)]
}

/**
 * The completion context at `caret` in a template: only inside an open `{{ … }}` tag, and not on the new name after
 * `as` or on a block keyword (`#if`, `/each`, `else`). After `.` a list macro, else a function or name.
 */
export function templateCompletionContext(text: string, caret: number): CompletionContext | null {
  const before = text.slice(0, caret)
  const open = before.lastIndexOf('{{')
  if (open < 0 || before.lastIndexOf('}}') > open) {
    return null
  }
  const typed = before.slice(open + 2)
  if ((typed.match(/"/g) ?? []).length % 2 === 1 || /\bas\s+[A-Za-z0-9_]*$/.test(typed) || /^\s*[#/][a-z]*$/.test(typed) || /^\s*else$/.test(typed)) {
    return null
  }
  const macro = /(?:[A-Za-z0-9_)\]])\.([a-z_]*)$/.exec(typed)
  if (macro) {
    const prefix = macro[1] ?? ''
    return { kind: 'macro', prefix, start: caret - prefix.length }
  }
  const name = /(?:^|[^A-Za-z0-9_.])([A-Za-z_][A-Za-z0-9_]*)$/.exec(typed)
  const prefix = name?.[1] ?? ''
  return { kind: 'name', prefix, start: caret - prefix.length }
}

/** §4.129: `md(formula)` inserts Markdown as it is (no raw HTML); it is a template tag, so the formula catalogue lacks it. */
const mdFunction: FormulaFunction = {
  name: 'md',
  group: 'Templates',
  signature: 'md(text)',
  returns: 'Markdown',
  description:
    'In a Markdown template, inserts the text as Markdown, as it is, instead of escaping it. Raw HTML is escaped, and links keep only https, http and mailto. Use it only inside {{ }}.',
  example: '{{ md(summary) }}',
  exampleResult: '**Bold** stays bold',
  parameters: [{ name: 'text', type: 'string', description: 'The Markdown to insert.', optional: false }],
}

/** The catalogue a template's completion and help use: the functions (with `md`) and macros; check kinds don't apply. */
export const templateCatalogue = (catalogue: RuleCatalogue): RuleCatalogue => ({
  ...catalogue,
  checkKinds: [],
  commonCheckKeys: [],
  functions: catalogue.functions.some((f) => f.name === 'md') ? catalogue.functions : [...catalogue.functions, mdFunction],
})

/** The template's own problem before saving or previewing: empty, or over §4.129's size. */
export function templateProblem(template: string): string | null {
  if (template.trim() === '') return 'Write the template: the document’s text with {{ formula }}, {{#if}} and {{#each}} tags.'
  if (template.length > TEMPLATE_MAX) return `The template is ${template.length.toLocaleString('en-GB')} characters; at most ${TEMPLATE_MAX.toLocaleString('en-GB')}.`
  return null
}

/** The document a preview returned: the API sends it as a JSON string in `output` (FR-618). */
export const renderedDocument = (output: unknown): string | null => (typeof output === 'string' ? output : null)

/** FR-618: a render failure comes back as one finding `<key>: RENDER_FAILED: <message>`; its message, or null. */
export function renderFailure(findings: readonly string[]): string | null {
  for (const f of findings) {
    const m = /^[^:]*: RENDER_FAILED: ([\s\S]*)$/.exec(f)
    if (m) return m[1] ?? ''
  }
  return null
}
