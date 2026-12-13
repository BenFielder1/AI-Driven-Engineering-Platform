// FR-540 (1.0.0): signs in to Tevrin web through the auth host's pages, the way a browser does (§4.123), with fetch and a
// small cookie jar. The Node twin of deploy/scripts/sign-in-via-auth.sh, used by the scripts/perf runners (Node 24).
//   1. GET  <web>/api/auth/signin?returnUrl=…  -> <auth>/connect/authorize -> <auth>/account/signin (the form)
//      With a live auth session the authorize request completes at once: back on web, signed in, no form.
//   2. POST the form (Email, Password and its antiforgery token) -> /connect/authorize -> <web>/api/auth/oidc/callback,
//      which sets web's tevrin.auth session cookie and XSRF-TOKEN.
//   3. When the Sign in page refuses the credentials and `register` is on, the same through the Create an account page
//      (prompt=create). FR-3: the first account of an empty database becomes Admin.
// Credentials are only posted to `authUrl`'s origin (or, without it, to the https or localhost origin web redirects to).
// Never logs cookies, tokens or the password.

/** A minimal cookie jar: cookies per host name (ports ignored, like browsers), path and attributes ignored. */
class CookieJar {
  #hosts = new Map()

  store(url, response) {
    const host = new URL(url).hostname.toLowerCase()
    const cookies = this.#hosts.get(host) ?? new Map()
    for (const line of response.headers.getSetCookie()) {
      const [pair, ...attributes] = line.split(';')
      const index = pair.indexOf('=')
      if (index <= 0) continue
      const name = pair.slice(0, index).trim()
      const value = pair.slice(index + 1).trim()
      const expired = attributes.some((a) => {
        const [key, v = ''] = a.trim().split('=')
        const k = key.toLowerCase()
        return (k === 'max-age' && Number(v) <= 0) || (k === 'expires' && Date.parse(v) <= Date.now())
      })
      if (expired || value === '') cookies.delete(name)
      else cookies.set(name, value)
    }
    this.#hosts.set(host, cookies)
  }

  get(url, name) {
    return this.#hosts.get(new URL(url).hostname.toLowerCase())?.get(name)
  }

  /** The Cookie header for a request to `url`. */
  header(url) {
    const cookies = this.#hosts.get(new URL(url).hostname.toLowerCase())
    return cookies ? [...cookies].map(([k, v]) => `${k}=${v}`).join('; ') : ''
  }
}

export class SignInError extends Error {
  /** @param {'refused' | 'rate-limited' | 'failed'} kind */
  constructor(kind, message) {
    super(message)
    this.kind = kind
  }
}

const origin = (url) => new URL(url).origin.toLowerCase()

/** Follows redirects by hand (so every hop's cookies are kept). Returns the last response, its URL and its text. */
async function go(jar, url, init = {}) {
  let method = init.method ?? 'GET'
  let body = init.body
  let headers = init.headers ?? {}
  for (let hop = 0; hop <= 10; hop++) {
    const cookie = jar.header(url)
    const response = await fetch(url, { method, body, headers: { ...headers, ...(cookie ? { cookie } : {}) }, redirect: 'manual' })
    jar.store(url, response)
    const location = response.headers.get('location')
    if (response.status >= 300 && response.status < 400 && location) {
      await response.arrayBuffer()
      const next = new URL(location, url)
      // A 307/308 keeps the method and body: never re-post (credentials) to another origin.
      if ((response.status === 307 || response.status === 308) && body !== undefined && next.origin !== new URL(url).origin) {
        throw new SignInError('refused', `a ${response.status} would re-post the form to ${next.origin}: refusing`)
      }
      url = next.href
      if (response.status !== 307 && response.status !== 308) {
        method = 'GET'
        body = undefined
        headers = {}
      }
      continue
    }
    return { response, url, text: await response.text() }
  }
  throw new SignInError('failed', `more than 10 redirects from ${new URL(url).pathname}`)
}

const decode = (attribute) =>
  attribute.replaceAll('&amp;', '&').replaceAll('&#x2B;', '+').replaceAll('&#x3D;', '=').replaceAll('&#x2F;', '/')

/**
 * Signs in and returns web's session: `cookie` (the Cookie header for web) and `xsrf` (the X-XSRF-TOKEN value).
 * Throws SignInError ('refused': don't retry, the account would lock out; 'rate-limited'; 'failed').
 * @param {{ webUrl: string, authUrl?: string, email: string, password: string, name?: string, register?: boolean, returnUrl?: string }} options
 */
export async function signInViaAuth({ webUrl, authUrl, email, password, name = 'Tevrin perf user', register = true, returnUrl = '/home' }) {
  const web = webUrl.replace(/\/$/, '')
  const jar = new CookieJar()
  const allowed = (o) =>
    authUrl ? o === origin(authUrl) : o.startsWith('https://') || /^http:\/\/(localhost|127\.0\.0\.1)(:\d+)?$/.test(o)

  const session = () => {
    const cookie = jar.header(web)
    const xsrf = decodeURIComponent(jar.get(web, 'XSRF-TOKEN') ?? '')
    return jar.get(web, 'tevrin.auth') ? { cookie, xsrf } : undefined
  }

  /** Step 1 (and 3 with create): the page on auth, or a session when the auth session is still alive. */
  async function start(create) {
    const query = `returnUrl=${encodeURIComponent(returnUrl)}${create ? '&prompt=create' : ''}`
    const page = await go(jar, `${web}/api/auth/signin?${query}`)
    if (page.response.status === 429) throw new SignInError('rate-limited', 'rate limited (429) on the way to the auth host')
    if (origin(page.url) === origin(web)) {
      const live = session()
      if (live) return { live }
      throw new SignInError('failed', `web answered ${page.response.status} at ${new URL(page.url).pathname} without a session (api couldn't start the flow)`)
    }
    if (page.response.status !== 200) throw new SignInError('failed', `the auth host answered ${page.response.status} at ${new URL(page.url).pathname}`)
    if (!allowed(origin(page.url))) {
      throw new SignInError('refused', `web redirected to ${origin(page.url)}, not the expected auth host: not posting credentials there`)
    }
    const action = page.text.match(/<form[^>]* action="([^"]*)"/)?.[1]
    const token = page.text.match(/name="__RequestVerificationToken"[^>]*value="([^"]*)"/)?.[1]
    if (!action || !token) throw new SignInError('failed', `no form on ${new URL(page.url).pathname}`)
    const target = new URL(decode(action), page.url)
    if (target.origin.toLowerCase() !== origin(page.url)) throw new SignInError('refused', `the form posts to ${target.origin}: refusing`)
    return { target: target.href, token }
  }

  /** Step 2: post the form; true when back on web with a session, false when the form came back (refused). */
  async function submit(target, fields) {
    const result = await go(jar, target, {
      method: 'POST',
      headers: { 'content-type': 'application/x-www-form-urlencoded' },
      body: new URLSearchParams(fields).toString(),
    })
    if (result.response.status === 429) throw new SignInError('rate-limited', 'rate limited (429) by the auth host')
    if (origin(result.url) === origin(web)) {
      if (session()) return true
      throw new SignInError('failed', `back on web (${new URL(result.url).pathname}) without a session: the callback failed, see api's log`)
    }
    if ((result.response.status === 200 || result.response.status === 400) && /<form[^>]* method="post"/.test(result.text)) return false
    throw new SignInError('failed', `the auth host answered ${result.response.status} after the post`)
  }

  let step = await start(false)
  if (step.live) return step.live
  if (await submit(step.target, { Email: email, Password: password, __RequestVerificationToken: step.token })) return session()
  if (!register) throw new SignInError('refused', 'the Sign in page refused the credentials')

  step = await start(true)
  if (step.live) return step.live
  if (await submit(step.target, { Email: email, Name: name, Password: password, __RequestVerificationToken: step.token })) return session()
  throw new SignInError('refused', "the Sign in and Create an account pages refused the credentials (the account exists with another password, or the password doesn't meet the rule)")
}
