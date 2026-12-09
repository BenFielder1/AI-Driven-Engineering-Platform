#!/usr/bin/env node
// A sample Tevrin consumer app (FR-507). Runs the flow of docs/guides/integrate-a-workflow.md:
//   token -> list workflows -> start a run (Idempotency-Key) -> poll until a gate or the end
//   -> approve the gate with decidedBy -> read the artifacts.
// No dependencies: Node 18 or newer (built-in fetch). Configuration comes from environment variables only.
//
// Required: AUTH_URL, API_URL, CLIENT_ID, CLIENT_SECRET
// Optional: WORKFLOW (slug; default: the first workflow listed), PIPELINE (id; default: the first pipeline),
//           INPUTS (a JSON object of input artifacts by key), SUBJECT (default "example"), APPROVAL_MODE,
//           DECIDED_BY (default "consumer-app-example"), MAX_WAIT_SECONDS (default 600)

const required = ['AUTH_URL', 'API_URL', 'CLIENT_ID', 'CLIENT_SECRET']
const missing = required.filter((name) => !process.env[name])
if (missing.length > 0) {
  console.error(`Set ${missing.join(', ')}. See examples/consumer-app/README.md.`)
  process.exit(2)
}

const authUrl = process.env.AUTH_URL.replace(/\/+$/, '')
const apiUrl = process.env.API_URL.replace(/\/+$/, '')
const subject = process.env.SUBJECT ?? 'example'
const decidedBy = process.env.DECIDED_BY ?? 'consumer-app-example'
const maxWaitMs = Number(process.env.MAX_WAIT_SECONDS ?? '600') * 1000
const finalStatuses = new Set(['completed', 'failed', 'cancelled'])

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))

/** The client credentials grant (RFC 6749 4.4) with client_secret_basic. */
async function getToken(scope) {
  const basic = Buffer.from(`${process.env.CLIENT_ID}:${process.env.CLIENT_SECRET}`).toString('base64')
  const body = new URLSearchParams({ grant_type: 'client_credentials' })
  if (scope) body.set('scope', scope)
  const response = await fetch(`${authUrl}/connect/token`, {
    method: 'POST',
    headers: { Authorization: `Basic ${basic}`, 'Content-Type': 'application/x-www-form-urlencoded' },
    body,
  })
  const text = await response.text()
  if (!response.ok) throw new Error(`token request failed: ${response.status} ${text}`)
  return JSON.parse(text).access_token
}

let token = ''
let tokenScope = ''

/** Calls the consumer API. Gets a new token on 401 and waits out a 429, each once per call. */
async function api(method, path, body, headers = {}) {
  for (let attempt = 0; attempt < 3; attempt++) {
    const response = await fetch(`${apiUrl}${path}`, {
      method,
      headers: {
        Authorization: `Bearer ${token}`,
        ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
        ...headers,
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
    if (response.status === 401 && attempt === 0) {
      token = await getToken(tokenScope)
      continue
    }
    if (response.status === 429 && attempt < 2) {
      await sleep(Math.max(1, Number(response.headers.get('Retry-After') ?? '1')) * 1000)
      continue
    }
    const text = await response.text()
    const json = text ? JSON.parse(text) : null
    if (!response.ok) {
      throw new Error(`${method} ${path} -> ${response.status} ${json?.errorCode ?? ''} ${json?.detail ?? text}`.trim())
    }
    return { status: response.status, headers: response.headers, json }
  }
  throw new Error(`${method} ${path} kept failing`)
}

// 1. A token with no scope lists the workflows this app can use.
token = await getToken('')
const list = await api('GET', '/v1/workflows')
const workflows = list.json.items
if (workflows.length === 0) {
  console.error('This app has no access to any workflow. Request access in Tevrin (Marketplace -> Use in an app).')
  process.exit(1)
}
console.log(`Workflows: ${workflows.map((w) => w.slug).join(', ')}`)
const workflow = workflows.find((w) => w.slug === process.env.WORKFLOW) ?? workflows[0]
if (process.env.WORKFLOW && workflow.slug !== process.env.WORKFLOW) {
  console.error(`The app has no access to '${process.env.WORKFLOW}'.`)
  process.exit(1)
}

// 2. A token for the workflow's scope, then its description (pipelines, inputs, gates).
tokenScope = workflow.scope
token = await getToken(tokenScope)
const description = (await api('GET', `/v1/workflows/${workflow.slug}`)).json
const pipeline = description.pipelines.find((p) => p.id === process.env.PIPELINE) ?? description.pipelines[0]
console.log(`Workflow ${description.slug} ${description.version}, pipeline ${pipeline.id}`)

// 3. Start a run. The Idempotency-Key makes a retry return the same run instead of starting another.
const request = { pipeline: pipeline.id, subject }
if (process.env.INPUTS) request.inputs = JSON.parse(process.env.INPUTS)
if (process.env.APPROVAL_MODE) request.approvalMode = process.env.APPROVAL_MODE
const idempotencyKey = `consumer-app-example-${Date.now()}`
const started = await api('POST', `/v1/workflows/${workflow.slug}/runs`, request, { 'Idempotency-Key': idempotencyKey })
const runId = started.json.id
console.log(`Started run ${runId} (${started.status}, ${started.headers.get('Location')})`)

// 4. Poll. Approve each pending gate with decidedBy. Stop at the end.
const deadline = Date.now() + maxWaitMs
let run = started.json
while (!finalStatuses.has(run.status)) {
  if (Date.now() > deadline) {
    console.error(`Gave up after ${maxWaitMs / 1000} s. The run is ${run.status}: ${runId}`)
    process.exit(1)
  }
  if (run.status === 'waiting_on_input') {
    console.error(`The run is waiting on an input. Pass it in INPUTS, or submit it to POST /v1/runs/${runId}/inputs/{artifactKey}.`)
    process.exit(1)
  }
  if (run.status === 'waiting_on_gate') {
    const gates = (await api('GET', `/v1/runs/${runId}/gates`)).json
    for (const gate of gates.filter((g) => g.status === 'pending')) {
      await api('POST', `/v1/runs/${runId}/gates/${gate.id}/approve`, { comment: 'Approved by the sample app', decidedBy })
      console.log(`Approved gate ${gate.type} as ${decidedBy}`)
    }
  }
  await sleep(2000)
  run = (await api('GET', `/v1/runs/${runId}`)).json
  console.log(`Status: ${run.status} (stage ${run.currentStage})`)
}

if (run.status !== 'completed') {
  console.error(`The run ended as ${run.status}. See the timeline: GET /v1/runs/${runId}/timeline`)
  process.exit(1)
}

// 5. Read the artifacts: the newest version of each, with its content.
const artifacts = (await api('GET', `/v1/runs/${runId}/artifacts`)).json
for (const artifact of artifacts) {
  const newest = artifact.versions[0]
  if (!newest) continue
  const version = (await api('GET', `/v1/runs/${runId}/artifacts/${encodeURIComponent(artifact.key)}/versions/${newest.version}`)).json
  console.log(`\n--- ${artifact.key} (version ${version.version}) ---\n${version.content}`)
}
console.log(`\nRun ${runId} completed.`)
