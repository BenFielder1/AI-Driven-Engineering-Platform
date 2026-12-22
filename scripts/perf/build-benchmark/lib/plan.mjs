// FR-639: the benchmark's fixed input (input/) and the plan rules both versions check it with.
// The rules are a copy of what PlanValidator, PathRules and PlanStepFields (1.1.0, FR-635) say about an Owner's edit without a
// stack, so a broken plan is found by the tests and not after a project was made. The instance still has the last word.
import { createHash } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

export const INPUT_DIR = join(dirname(fileURLToPath(import.meta.url)), '..', 'input')
export const MAX_FILES_PER_STEP = 20

/** The fields a plan has from 1.1.0 on (FR-635). 1.0.0 ignores them, so they are left out of its plan. */
export const NEW_FIELDS = ['sections', 'read', 'shared']

const sha256 = (text) => createHash('sha256').update(text, 'utf8').digest('hex')
const readInput = (name) => readFileSync(join(INPUT_DIR, name), 'utf8').replaceAll('\r\n', '\n').trim()

export function loadInput() {
  const request = readInput('project-request.md')
  const specification = readInput('specification.md')
  const { steps } = JSON.parse(readInput('plan.json'))
  return {
    request,
    specification,
    steps,
    /** The same for every version: the plan is hashed without the 1.1.0 fields. */
    hash: sha256(JSON.stringify([request, specification, withoutNewFields(steps).map(canonicalStep)])),
  }
}

export function withoutNewFields(steps) {
  return steps.map((step) => Object.fromEntries(Object.entries(step).filter(([name]) => !NEW_FIELDS.includes(name))))
}

/** The plan document an Owner would save: Tevrin renders the readable list from the block again. */
export function planDocument(steps) {
  const json = JSON.stringify({ format: 1, steps }, null, 2).replaceAll('`', '\\u0060')
  return `# Implementation plan\n\n\`\`\`tevrin-plan\n${json}\n\`\`\`\n`
}

/** The steps of a saved plan document. */
export function readPlanDocument(markdown) {
  const blocks = [...markdown.replaceAll('\r\n', '\n').matchAll(/^```tevrin-plan[ \t]*\n([\s\S]*?)\n```[ \t]*$/gm)]
  if (blocks.length !== 1) throw new Error(`The saved plan has ${blocks.length} plan blocks, not one.`)
  return JSON.parse(blocks[0][1]).steps
}

/** A step with only what decides how it runs, so a saved plan can be compared with the one that was sent. */
export function canonicalStep(step) {
  return {
    number: step.number,
    title: step.title,
    task: step.task,
    files: step.files.map((f) => ({ path: f.path, action: f.action })),
    dependencies: step.dependencies ?? [],
    userInstructions: step.userInstructions ?? null,
    covers: step.covers ?? [],
    ...Object.fromEntries(NEW_FIELDS.filter((name) => Array.isArray(step[name])).map((name) => [name, step[name]])),
  }
}

export const samePlan = (a, b) => JSON.stringify(a.map(canonicalStep)) === JSON.stringify(b.map(canonicalStep))

// ---- The specification ----------------------------------------------------------------------------------------------

const withoutNumber = (title) => title.replace(/^(?:section\s+)?\d+(?:\.\d+)*[.)]?\s+/i, '').trim().toLowerCase()

/** Heading titles outside code fences, without their numbers, in lower case. */
export function headingsOf(specification) {
  const titles = []
  let fenced = false
  for (const line of specification.split('\n')) {
    if (/^\s*(```|~~~)/.test(line)) fenced = !fenced
    const heading = fenced ? null : /^#{1,6}\s+(.+?)\s*#*\s*$/.exec(line.trim())
    if (heading) titles.push(withoutNumber(heading[1]))
  }
  return titles
}

export const requirementsOf = (specification) => [...specification.matchAll(/^#{1,6}\s+(FR-\d+)\b/gm)].map((m) => m[1])

/** SpecSections.Required (FR-28). */
export const REQUIRED_SECTIONS = [
  'Overview', 'Functional Requirements', 'Technical Architecture', 'Data Models', 'API Contracts', 'Feature Specifications',
  'Design System & UI/UX', 'Security & Authentication', 'Testing Strategy', 'Deployment & Infrastructure', 'Open Questions',
]

// ---- The plan rules -------------------------------------------------------------------------------------------------

const unsafePath = (path) =>
  path.length === 0 || path.startsWith('/') || /[:<>"|?*`\\\u0000-\u001f]/.test(path) ||
  path.split('/').some((s) => s === '' || s === '.' || s === '..' || /[. ]$/.test(s) || /~\d/.test(s) || s.toLowerCase() === '.git' ||
    /^(con|prn|aux|nul|com\d|lpt\d)$/i.test(s.split('.')[0]))

const protectedPath = (path) =>
  /^\.(tevrin|github\/workflows|circleci)\//i.test(path) || /(^|\/)(\.env(\..*)?|package-lock\.json|yarn\.lock|pnpm-lock\.yaml|bun\.lockb?)$/i.test(path)

/** Every step each step depends on, directly or through others. */
export function dependencyClosure(steps) {
  const closure = new Map()
  for (const step of steps) {
    const all = new Set()
    for (const d of step.dependencies.filter((n) => n >= 1 && n < step.number)) {
      all.add(d)
      for (const inherited of closure.get(d) ?? []) all.add(inherited)
    }
    closure.set(step.number, all)
  }
  return closure
}

/** Why the plan would be refused; empty when it is valid. `specification` turns on the checks against headings and requirements. */
export function planProblems(steps, { maxFiles = MAX_FILES_PER_STEP, specification } = {}) {
  const problems = []
  const created = new Map()
  const say = (step, text) => problems.push(`Step ${step.number} ${text}`)
  const headings = specification ? new Set(headingsOf(specification)) : null
  const requirements = specification ? new Set(requirementsOf(specification)) : null
  const usesNewFields = steps.some((s) => NEW_FIELDS.some((f) => s[f] !== undefined))
  if (steps.length === 0) problems.push('The plan has no steps.')

  steps.forEach((step, i) => {
    if (step.number !== i + 1) problems.push(`Position ${i + 1} has number ${step.number}.`)
    if (!step.title?.trim() || step.title.length > 200) say(step, 'needs a title of at most 200 characters.')
    if (!step.task?.trim()) say(step, 'has no task.')
    if (step.agent !== undefined && step.agent !== 'generalist') say(step, 'names an agent, but the project has no stack.')
    if (new Set(step.dependencies).size !== step.dependencies.length) say(step, 'lists a dependency twice.')
    for (const d of step.dependencies) if (d < 1 || d >= step.number) say(step, `depends on step ${d}, which isn't an earlier step.`)
    if (step.files.length === 0) say(step, 'declares no files.')
    if (step.files.length > maxFiles) say(step, `declares ${step.files.length} files; at most ${maxFiles} are allowed.`)
    const own = new Set()
    for (const { path, action } of step.files) {
      if (unsafePath(path)) say(step, `declares the unsafe path '${path}'.`)
      if (protectedPath(path)) say(step, `declares the protected path '${path}'.`)
      if (own.has(path)) say(step, `declares '${path}' twice.`)
      own.add(path)
      if (action !== 'create' && action !== 'modify') say(step, `has the unknown action '${action}'.`)
      if (action !== 'create') continue
      if (created.has(path)) say(step, `creates '${path}', which step ${created.get(path)} creates.`)
      else created.set(path, step.number)
    }
    for (const id of step.covers ?? []) if (!/^FR-\d+$/.test(id) || requirements?.has(id) === false) say(step, `covers '${id}', which isn't a requirement.`)
    if (usesNewFields && !step.covers?.length) say(step, 'covers nothing.')
    for (const s of step.sections ?? []) if (headings?.has(withoutNumber(s)) === false) say(step, `names the section '${s}', which isn't a heading.`)
  })

  const before = dependencyClosure(steps)
  for (const step of steps) {
    for (const { path } of step.files.filter((f) => f.action === 'modify')) {
      const creator = created.get(path)
      // The repository is empty at the start, so a file that is modified must come from an earlier step.
      if (creator === undefined) say(step, `modifies '${path}', which no step creates.`)
      else if (!before.get(step.number).has(creator)) say(step, `modifies '${path}' but doesn't depend on step ${creator}.`)
    }
    for (const path of step.read ?? []) {
      const creator = created.get(path)
      if (creator === undefined) say(step, `reads '${path}', which no step creates.`)
      else if (!before.get(step.number).has(creator)) say(step, `reads '${path}' but doesn't depend on step ${creator}.`)
    }
  }
  if (usesNewFields) {
    for (const [a, b] of pairs(steps)) {
      const shared = a.files.find((f) => b.files.some((g) => g.path.toLowerCase() === f.path.toLowerCase()))
      if (shared && !before.get(b.number).has(a.number)) problems.push(`Steps ${a.number} and ${b.number} both change '${shared.path}' without a dependency.`)
    }
  }
  return problems
}

const pairs = (steps) => steps.flatMap((a, i) => steps.slice(i + 1).map((b) => [a, b]))

// ---- §4.137: which steps may run together ----------------------------------------------------------------------------

export function clash(a, b) {
  const lower = (values) => (values ?? []).map((v) => v.toLowerCase())
  const common = (left, right) => lower(left).some((v) => lower(right).includes(v))
  const [filesA, filesB] = [a.files.map((f) => f.path), b.files.map((f) => f.path)]
  return common(filesA, filesB) || common(a.shared, b.shared) || common(a.read, filesB) || common(filesA, b.read)
}

/** The rounds the plan would run in when every step took the same time. */
export function rounds(steps, atOnce) {
  const done = new Set()
  const result = []
  while (done.size < steps.length) {
    const running = []
    for (const step of steps) {
      if (running.length < atOnce && !done.has(step.number) && step.dependencies.every((d) => done.has(d)) && running.every((r) => !clash(step, r))) running.push(step)
    }
    if (running.length === 0) throw new Error('The plan can\'t finish.')
    running.forEach((s) => done.add(s.number))
    result.push(running.map((s) => s.number))
  }
  return result
}
