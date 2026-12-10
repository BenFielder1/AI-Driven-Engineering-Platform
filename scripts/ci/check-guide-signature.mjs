#!/usr/bin/env node
// CI (FR-503): the webhook verifier snippets in docs/guides/integrate-a-workflow.md accept the guide's own test vector.
// The TypeScript snippet is extracted from the markdown and run (Node 22.6+ strips its types; CI uses frontend/.nvmrc);
// the Python snippet runs with python3 (or python) when one is on PATH, and is required when CI is set.
// The vector (secret, body, t, header, accept and refuse times) is read from the guide's "Test vector" paragraph, and the
// header is also recomputed here with node:crypto, so the paragraph itself can't drift.
//
// Usage: node scripts/ci/check-guide-signature.mjs   Exit 0 when every check passes, 1 otherwise.
import { createHmac } from 'node:crypto'
import { spawnSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import path from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..')
const guidePath = path.join(root, 'docs', 'guides', 'integrate-a-workflow.md')
const guide = readFileSync(guidePath, 'utf8').replace(/\r\n/g, '\n')
let failures = 0

function check(ok, message) {
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${message}`)
  if (!ok) failures++
}

function block(lang, marker) {
  const re = new RegExp('```' + lang + '\\n([\\s\\S]*?)```', 'g')
  for (const m of guide.matchAll(re)) if (m[1].includes(marker)) return m[1]
  console.error(`::error::FR-503: no \`\`\`${lang} block containing ${marker} in ${guidePath}`)
  process.exit(1)
}

const para = guide.split('\n').find((l) => l.startsWith('**Test vector.**'))
const vector = para && {
  secret: /secret `([^`]+)`/.exec(para)?.[1],
  body: /body `([^`]+)`/.exec(para)?.[1],
  header: /header is `([^`]+)`/.exec(para)?.[1],
  accept: Number(/now=(\d+)` to your function and it must accept/.exec(para)?.[1]),
  refuse: Number(/With `now=(\d+)` it must refuse/.exec(para)?.[1]),
}
if (!vector || !vector.secret || !vector.body || !vector.header || !vector.accept || !vector.refuse) {
  console.error('::error::FR-503: the guide\'s "Test vector" paragraph could not be read')
  process.exit(1)
}

const t = /^t=(\d+),/.exec(vector.header)?.[1]
const expected = createHmac('sha256', vector.secret).update(`${t}.${vector.body}`).digest('hex')
check(vector.header === `t=${t},v1=${expected}`, 'the documented header is HMAC-SHA256(secret, "<t>.<body>") in lowercase hex')

const other = createHmac('sha256', 'rotated').update(`${t}.${vector.body}`).digest('hex')
const twoSignatures = `t=${t},v1=${other},v1=${expected}`
const cases = [
  ['accepts the vector', vector.header, vector.body, [vector.secret], vector.accept, true],
  ['refuses it past the tolerance', vector.header, vector.body, [vector.secret], vector.refuse, false],
  ['refuses another secret', vector.header, vector.body, ['other'], vector.accept, false],
  ['refuses a changed body', vector.header, vector.body.replace('1', '2'), [vector.secret], vector.accept, false],
  ['accepts either of two v1 values', twoSignatures, vector.body, [vector.secret], vector.accept, true],
  ['refuses a missing header', '', vector.body, [vector.secret], vector.accept, false],
]

// TypeScript: the exported verifyTevrinSignature, loaded as a .mts module.
const dir = mkdtempSync(path.join(tmpdir(), 'tevrin-guide-'))
try {
  const file = path.join(dir, 'verify.mts')
  writeFileSync(file, block('ts', 'verifyTevrinSignature'))
  const { verifyTevrinSignature } = await import(pathToFileURL(file).href)
  for (const [name, header, body, secrets, now, want] of cases) {
    check(verifyTevrinSignature(header || undefined, Buffer.from(body, 'utf8'), secrets, now) === want, `TypeScript ${name}`)
  }
} finally {
  rmSync(dir, { recursive: true, force: true })
}

// Python: the verify_tevrin_signature function, run with the same cases.
const python = ['python3', 'python'].find((cmd) => spawnSync(cmd, ['--version']).status === 0)
if (!python) {
  check(!process.env.CI, 'Python snippet (no python3 on PATH)')
} else {
  const program = `${block('python', 'verify_tevrin_signature')}
import json, sys
cases = json.loads(sys.stdin.read())
print(json.dumps([verify_tevrin_signature(h or None, b.encode("utf-8"), s, now=n) for (_, h, b, s, n, _) in cases]))
`
  const run = spawnSync(python, ['-I', '-c', program], { input: JSON.stringify(cases), encoding: 'utf8' })
  if (run.status !== 0) {
    check(false, `Python snippet ran: ${run.stderr.trim()}`)
  } else {
    const results = JSON.parse(run.stdout)
    cases.forEach(([name, , , , , want], i) => check(results[i] === want, `Python ${name}`))
  }
}

if (failures > 0) {
  console.error(`::error::FR-503: ${failures} guide signature check(s) failed`)
  process.exit(1)
}
