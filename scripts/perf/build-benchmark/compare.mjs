#!/usr/bin/env node
// FR-639: the table for PROGRESS.md and the check of SPEC §1's two targets, from run.mjs's result files. Free: no network.
// Usage: node scripts/perf/build-benchmark/compare.mjs [result.json …]     (default: every file in results/)
import { readdirSync, readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { mismatches, report } from './lib/measure.mjs'

const folder = join(dirname(fileURLToPath(import.meta.url)), 'results')
let files = process.argv.slice(2)
if (files.length === 0) {
  try {
    files = readdirSync(folder).filter((f) => f.endsWith('.json')).map((f) => join(folder, f))
  } catch {
    // No run yet: said below.
  }
}
if (files.length === 0) {
  console.error('No results yet. Run run.mjs first, or name the result files.')
  process.exit(2)
}
const results = files.map((f) => JSON.parse(readFileSync(f, 'utf8')))
const problems = mismatches(results)
if (problems.length) {
  console.error(`These results can't be compared:\n- ${problems.join('\n- ')}\nName the files that belong together.`)
  process.exit(1)
}
console.log(report(results))
