// FR-550: docs freshness check. Fails when a current docs page uses a retired term.
//
// Usage (from the repo root):  node scripts/ci/check-docs-terms.mjs
//
// Current pages are every docs/**/*.md except the frozen version folders (docs/0.*), the frozen 1.0.0 folder
// (docs/1.0.0, which also holds the design research note), the history pages (docs/history) and the upgrading pages (docs/operations/upgrading-*.md), which
// name the old terms on purpose. A deliberate mention elsewhere goes in scripts/ci/docs-terms-allow.txt.
//
// No dependencies: Node only.
import { readdirSync, readFileSync, existsSync } from 'node:fs'
import { dirname, join, relative, sep } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..')
const docsDir = join(root, 'docs')
const allowFile = join(root, 'scripts', 'ci', 'docs-terms-allow.txt')

// The five official pack guides moved from docs/guides/ to docs/packs/ (FR-548).
const movedGuides = ['impulse-coaching', 'job-applications', 'content-studio', 'forecasting-desk', 'market-research-desk']

const terms = [
  { name: '"SDLC project" (say "build project")', re: /SDLC projects?/i },
  { name: '"Pipeline tab" (removed in 1.0.0)', re: /Pipeline tab/i },
  { name: '/api/auth/login (removed in 1.0.0)', re: /\/api\/auth\/login/ },
  { name: '/api/auth/register (removed in 1.0.0)', re: /\/api\/auth\/register/ },
  // /api/projects is the API and stays. An app URL is /projects or /projects/... (now /build).
  { name: 'an app URL under /projects/ (now /build/)', re: /(?<![\w.-])(?<!\/api)\/projects(?![\w-])/ },
  {
    name: 'a link to a moved pack guide (now docs/packs/)',
    re: new RegExp(String.raw`(?<![\w-])(${movedGuides.join('|')})-pack(?![\w-])`),
  },
]

const skipped = (rel) =>
  /^0\./.test(rel) || rel.startsWith('1.0.0/') || rel.startsWith('history/') || /^operations\/upgrading-[^/]*\.md$/.test(rel) ||
  rel.startsWith('_site/') || rel.startsWith('vendor/') || rel.startsWith('node_modules/') || rel.startsWith('.')

function* walk(dir) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const full = join(dir, entry.name)
    if (entry.isDirectory()) yield* walk(full)
    else if (entry.name.endsWith('.md')) yield full
  }
}

// Allowlist lines: `<path relative to docs/> | <the exact line, trimmed>`. `#` starts a comment line.
const allowed = new Set()
if (existsSync(allowFile)) {
  for (const raw of readFileSync(allowFile, 'utf8').split(/\r?\n/)) {
    const line = raw.trim()
    if (line === '' || line.startsWith('#')) continue
    const bar = line.indexOf(' | ')
    if (bar < 0) {
      console.error(`docs-terms-allow.txt: bad line (want "path | line text"): ${line}`)
      process.exit(2)
    }
    allowed.add(`${line.slice(0, bar).trim()}\n${line.slice(bar + 3).trim()}`)
  }
}

const failures = []
const used = new Set()
for (const file of walk(docsDir)) {
  const rel = relative(docsDir, file).split(sep).join('/')
  if (skipped(rel)) continue
  let front = false
  readFileSync(file, 'utf8').split(/\r?\n/).forEach((text, i) => {
    // Front matter is not prose: redirect_from names the old guide URLs.
    if (i === 0 && text === '---') front = true
    else if (front && text === '---') {
      front = false
      return
    }
    if (front) return
    const hit = terms.find((t) => t.re.test(text))
    if (!hit) return
    const key = `${rel}\n${text.trim()}`
    if (allowed.has(key)) used.add(key)
    else failures.push(`docs/${rel}:${i + 1}: ${hit.name}\n    ${text.trim().slice(0, 160)}`)
  })
}

const stale = [...allowed].filter((k) => !used.has(k))
for (const k of stale) failures.push(`docs-terms-allow.txt: entry matches no line any more, remove it: ${k.replace('\n', ' | ').slice(0, 160)}`)

if (failures.length > 0) {
  console.error(`check-docs-terms: ${failures.length} problem(s)\n`)
  console.error(failures.join('\n'))
  console.error('\nFix the page, or add the exact line to scripts/ci/docs-terms-allow.txt with a reason.')
  process.exit(1)
}
console.log('check-docs-terms: ok')
