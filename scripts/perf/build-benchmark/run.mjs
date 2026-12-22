#!/usr/bin/env node
// FR-639: one run of the Build benchmark on a running Tevrin instance. It COSTS MONEY on the provider you name. See README.md.
// Only talks to the instance's HTTP API. Provider keys stay in Tevrin: this script never asks for, reads or prints one.
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { parseArgs } from 'node:util'
import { createApi, openSession } from './lib/api.mjs'
import { collect, createStop, defaultBudget, LABELS, runBenchmark } from './lib/benchmark.mjs'
import { TABLE_HEAD, tableRow } from './lib/measure.mjs'

const USAGE = `Usage: node scripts/perf/build-benchmark/run.mjs --label <${Object.keys(LABELS).join('|')}> --provider <id> --model <id>
         --yes-this-costs-money-on <the same provider id>
  --parallel <1-3>        Must agree with the label (default: what the label says)
  --base-url <url>        The Tevrin web address (default http://localhost:8080)
  --auth-url <url>        The auth host that may get your password (default: where the web address redirects)
  --token-budget <n>      The project's token budget, every token counted (default 12000000 for 1.0.0, else 40000000)
  --connection <id>       Which of your connections to use, when you have several
  --timeout-hours <n>     Pause after this long (default 12)
  --out <folder>          Where the JSON result goes (default scripts/perf/build-benchmark/results)
  --collect <project id>  Only measure an existing benchmark project again (free; needs no confirmation)
Sign-in: TEVRIN_EMAIL and TEVRIN_PASSWORD, or TEVRIN_TOKEN (an API token), from the environment.`

/** The checked options, or an Error that says what is wrong. */
export function readOptions(argv) {
  const text = { type: 'string' }
  const { values } = parseArgs({
    args: argv,
    options: {
      label: text, provider: text, model: text, parallel: text, 'base-url': text, 'auth-url': text, 'token-budget': text, connection: text,
      'timeout-hours': text, out: text, collect: text, 'yes-this-costs-money-on': text, help: { type: 'boolean' },
    },
  })
  if (values.help) return { help: true }
  for (const name of ['label', 'provider', 'model']) if (!values[name]) throw new Error(`--${name} is missing.`)
  const parallel = LABELS[values.label]
  if (!parallel) throw new Error(`--label is one of ${Object.keys(LABELS).join(', ')}.`)
  if (values.parallel && Number(values.parallel) !== parallel) throw new Error(`--parallel ${values.parallel} doesn't agree with the label ${values.label}.`)
  const number = (name, fallback, min) => {
    const value = values[name] === undefined ? fallback : Number(values[name])
    if (!Number.isFinite(value) || value < min) throw new Error(`--${name} is a number of at least ${min}.`)
    return value
  }
  if (!values.collect && values['yes-this-costs-money-on'] !== values.provider) {
    throw new Error(`This run costs money on ${values.provider}. To go ahead, add: --yes-this-costs-money-on ${values.provider}`)
  }
  return {
    label: values.label,
    provider: values.provider,
    model: values.model,
    connection: values.connection,
    baseUrl: values['base-url'] ?? 'http://localhost:8080',
    authUrl: values['auth-url'],
    tokenBudget: Math.floor(number('token-budget', defaultBudget(values.label), 1_000)),
    timeoutHours: number('timeout-hours', 12, 0.1),
    out: values.out ?? join(dirname(fileURLToPath(import.meta.url)), 'results'),
    collect: values.collect,
  }
}

async function main() {
  let options
  try {
    options = readOptions(process.argv.slice(2))
  } catch (error) {
    console.error(`${error.message}\n\n${USAGE}`)
    return 2
  }
  if (options.help) {
    console.log(USAGE)
    return 0
  }

  const log = (line) => console.error(`${new Date().toISOString().slice(11, 19)} ${line}`)
  const stop = createStop()
  process.on('SIGINT', () => {
    if (stop.requested) process.exit(130)
    log('Stopping: pausing execution. Press Ctrl+C again to leave at once (the run then goes on, and costs, on the server).')
    stop.request()
  })
  const session = await openSession({ baseUrl: options.baseUrl, authUrl: options.authUrl, env: process.env })
  try {
    const call = createApi({ baseUrl: options.baseUrl, token: session.token })
    const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))
    const result = options.collect
      ? await collect({ ...options, tokenBudget: undefined, projectId: options.collect }, { call })
      : await runBenchmark(options, { call, stop, log, sleep })
    mkdirSync(options.out, { recursive: true })
    const file = join(options.out, `${options.label}-${result.projectId}.json`)
    writeFileSync(file, `${JSON.stringify(result, null, 2)}\n`)
    log(`Run ${result.status}. Result: ${file}`)
    if (result.status !== 'completed') log(`Project ${result.projectId} is still there. After resuming it in Tevrin, measure it with --collect ${result.projectId}. A resumed run's time isn't comparable.`)
    console.log(`${TABLE_HEAD}\n${tableRow([result])}`)
    return result.status === 'completed' ? 0 : result.status === 'stopped' ? 130 : 1
  } finally {
    await session.revoke()
  }
}

if (process.argv[1] && fileURLToPath(import.meta.url).toLowerCase() === process.argv[1].toLowerCase()) {
  main().then(
    (code) => (process.exitCode = code),
    (error) => {
      console.error(error.message)
      process.exitCode = 1
    },
  )
}
