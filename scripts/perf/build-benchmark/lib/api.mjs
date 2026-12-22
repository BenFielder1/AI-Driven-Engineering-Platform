// The HTTP side of the benchmark: a bearer token for the run, and calls that survive a short outage while a run goes on for hours.
// Never logs a token, a cookie or a password.
import { signInViaAuth } from '../../sign-in-via-auth.mjs'

const pause = (ms) => new Promise((resolve) => setTimeout(resolve, ms))
const DAY = 86_400_000

export class ApiError extends Error {
  constructor(method, path, status, problem) {
    const details = Array.isArray(problem?.details) ? ` ${problem.details.join(' ')}` : problem?.errors ? ` ${JSON.stringify(problem.errors)}` : ''
    super(`${method} ${path} answered ${status} ${problem?.errorCode ?? ''} ${problem?.detail ?? problem?.title ?? ''}${details}`.replaceAll(/\s+/g, ' ').slice(0, 1000))
    this.status = status
    this.code = problem?.errorCode
  }
}

/** `call(method, path, body)`: the JSON answer. A GET is tried again for `outageMs` when the instance can't be reached. */
export function createApi({ baseUrl, token, fetch: send = fetch, sleep = pause, outageMs = 300_000 }) {
  const base = baseUrl.replace(/\/$/, '')
  const attempt = async (method, path, body) => {
    let response
    let text
    try {
      response = await send(base + path, {
        method,
        headers: { authorization: `Bearer ${token}`, ...(body === undefined ? {} : { 'content-type': 'application/json' }) },
        body: body === undefined ? undefined : JSON.stringify(body),
      })
      text = await response.text()
    } catch (error) {
      return { failure: new Error(`${method} ${path} got no answer (${error.cause?.code ?? error.message})`), passing: true }
    }
    let json = null
    try {
      json = text ? JSON.parse(text) : null
    } catch {
      // Not JSON, e.g. a proxy's page: only the status is used.
    }
    if (response.ok) return { json }
    return { failure: new ApiError(method, path, response.status, json), passing: response.status === 429 || response.status >= 500 }
  }

  return async function call(method, path, body) {
    let waited = 0
    let wait = 2_000
    for (;;) {
      const { json, failure, passing } = await attempt(method, path, body)
      if (!failure) return json
      if (method !== 'GET' || !passing || waited >= outageMs) throw failure
      await sleep(wait)
      waited += wait
      wait = Math.min(wait * 2, 30_000)
    }
  }
}

/**
 * The token of this run: TEVRIN_TOKEN as given, else one made after signing in with TEVRIN_EMAIL and TEVRIN_PASSWORD. `revoke` ends
 * only a token made here.
 */
export async function openSession({ baseUrl, authUrl, env, fetch: send = fetch }) {
  if (env.TEVRIN_TOKEN) return { token: env.TEVRIN_TOKEN, revoke: async () => {} }
  if (!env.TEVRIN_EMAIL || !env.TEVRIN_PASSWORD) throw new Error('Set TEVRIN_EMAIL and TEVRIN_PASSWORD, or TEVRIN_TOKEN (an API token from Settings).')
  const base = baseUrl.replace(/\/$/, '')
  const signedIn = await signInViaAuth({ webUrl: base, authUrl, email: env.TEVRIN_EMAIL, password: env.TEVRIN_PASSWORD, register: false })
  const headers = { cookie: signedIn.cookie, 'X-XSRF-TOKEN': signedIn.xsrf, 'content-type': 'application/json' }
  const response = await send(`${base}/api/me/tokens`, {
    method: 'POST',
    headers,
    body: JSON.stringify({ name: `build benchmark ${new Date().toISOString()}`, expiresAt: new Date(Date.now() + 2 * DAY).toISOString() }),
  })
  if (!response.ok) throw new Error(`Making an API token for the run failed with ${response.status}.`)
  const { id, token } = await response.json()
  return {
    token,
    async revoke() {
      const revoked = await send(`${base}/api/me/tokens/${id}`, { method: 'DELETE', headers }).catch(() => null)
      if (!revoked?.ok) console.error('Warning: the run\'s API token ("build benchmark …") could not be revoked. It ends within 2 days; revoke it in Settings.')
    },
  }
}
