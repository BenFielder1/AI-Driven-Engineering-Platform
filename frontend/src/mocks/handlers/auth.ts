import { http, HttpResponse } from 'msw'

import { XSRF_COOKIE, XSRF_HEADER, type Schemas } from '../../api/client'
import { problem } from './problem'

type User = Schemas['UserDto']
type Token = Schemas['ApiTokenDto']

interface StoredUser extends User {
  password: string
}

/** FR-588: the auth host's Change password page. */
export const PASSWORD_URL = 'https://auth.tevrin.example/account/password'

/** In-memory auth backend for tests (reset after each test by src/test/setup.ts). */
export const authDb = {
  users: [] as StoredUser[],
  currentUserId: null as string | null,
  /** FR-2, FR-80: how "Continue with GitHub" signs in (`none` hides it). */
  githubMode: 'none' as Schemas['GitHubSignInMode'],
  /** FR-131: "Continue with GitLab" instances (kept in sync by mocks/handlers/gitlab.ts). */
  gitlabSignIn: [] as Schemas['GitLabInstanceSummaryDto'][],
  /** FR-134: "Continue with Bitbucket" (the consumer is configured; kept in sync by mocks/handlers/bitbucket.ts). */
  bitbucketSignIn: false,
  tokens: [] as Token[],
  xsrfCounter: 0,
  /** XSRF values the "server" accepts (the latest issued one). */
  validXsrf: null as string | null,
  /** FR-483: SMTP is configured, so an account can ask for a verification link (`AuthProvidersDto.emailVerification`). */
  emailVerification: false,
  /** FR-483: verification links sent today per user id (the cap is 5, then 429 RATE_LIMITED). */
  verificationRequests: new Map<string, number>(),
  /** FR-483, D-1.0.0-61: verification tokens a test hands out: who they verify and whether they're still usable. */
  verificationTokens: new Map<string, { userId: string; state: 'valid' | 'used' | 'expired' }>(),
  /** FR-588: the auth host's Change password page (`AuthProvidersDto.passwordUrl`); null hides the link. */
  passwordUrl: PASSWORD_URL as string | null,
  /** FR-590: saved preferences per user id (absent: the defaults). */
  preferences: new Map<string, StoredPreferences>(),
  /** FR-589: uploads per user id in the current window (10, then 429 RATE_LIMITED). */
  avatarUploads: new Map<string, number>(),
  /**
   * FR-589: what the "server" finds in the next upload. Under jsdom the multipart parts arrive empty (see user-packs.ts
   * `uploadsOf`), so the bytes can't be sniffed: a test stages the rejection reason instead (null: a good picture).
   */
  nextAvatarRejection: null as null | 'empty' | 'too_large' | 'unsupported_type' | 'animated' | 'too_many_pixels' | 'unreadable',
  /** Every PUT /api/me/preferences body, in order. */
  preferenceWrites: [] as Schemas['UpdateUserPreferencesRequest'][],
}

/** FR-589: uploads per user before PUT /api/me/avatar answers 429 (D-1.1.0-26: 10 per 10 minutes). */
export const AVATAR_UPLOADS_PER_WINDOW = 10

/** FR-590: what GET /api/me/preferences answers before the user saves any (`updatedAt` null). */
export const DEFAULT_PREFERENCES: Schemas['UserPreferencesDto'] = {
  theme: 'system',
  timelineVerbosity: 'detailed',
  timeZone: null,
  updatedAt: null,
}

/** FR-590: when fixtures' saved preferences were saved, unless they say. */
export const PREFERENCES_SAVED_AT = '2026-12-01T09:00:00Z'

/** A user's saved preferences; a fixture may leave out `updatedAt` (saved at PREFERENCES_SAVED_AT). */
export type StoredPreferences = Omit<Schemas['UserPreferencesDto'], 'updatedAt'> & { updatedAt?: string | null }

/** FR-536: the end-session URL `POST /api/auth/logout` returns (the auth host's, with the registered post-logout URI). */
export const END_SESSION_URL =
  'https://auth.tevrin.example/connect/endsession?client_id=tevrin-web&post_logout_redirect_uri=https%3A%2F%2Ftevrin.example%2F'

/** FR-483: links a day before POST /api/auth/verify-email answers 429. */
export const VERIFICATION_LINKS_PER_DAY = 5

let idCounter = 0
export const nextId = () => {
  idCounter += 1
  return `00000000-0000-7000-8000-${String(idCounter).padStart(12, '0')}`
}

export function resetAuthDb() {
  authDb.users = []
  authDb.currentUserId = null
  authDb.githubMode = 'none'
  authDb.gitlabSignIn = []
  authDb.bitbucketSignIn = false
  authDb.tokens = []
  authDb.xsrfCounter = 0
  authDb.validXsrf = null
  authDb.emailVerification = false
  authDb.verificationRequests = new Map()
  authDb.verificationTokens = new Map()
  authDb.passwordUrl = PASSWORD_URL
  authDb.preferences = new Map()
  authDb.avatarUploads = new Map()
  authDb.nextAvatarRejection = null
  authDb.preferenceWrites = []
  document.cookie = `${XSRF_COOKIE}=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/`
}

function toDto(stored: StoredUser): User {
  const { id, email, name, systemRole, avatarUrl, githubLinked, commitCreditOptOut, emailVerified, hasPassword } = stored
  return {
    id,
    email,
    name,
    systemRole,
    avatarUrl,
    githubLinked,
    commitCreditOptOut,
    emailVerified: emailVerified === true,
    avatarUploaded: avatarUrl !== null,
    hasPassword: hasPassword ?? true,
  }
}

/** FR-587: the server's display-name rule (ProfileRules.DisplayName): trimmed, 1–80 code points, no control characters. */
function displayNameError(name: string): string | null {
  const trimmed = name.trim()
  if (trimmed === '') {
    return 'Enter your name.'
  }
  if (/[\p{Cc}\u2028\u2029]/u.test(trimmed)) {
    return "Your name can't contain control characters."
  }
  return Array.from(trimmed).length > 80 ? 'Your name can be at most 80 characters.' : null
}

const TIME_ZONE = /^[A-Za-z][A-Za-z0-9_+-]*(\/[A-Za-z0-9_+-]+)*$/

/** A stable 64-hex "content hash" for the n-th mock upload. */
function mockHash(n: number): string {
  return (Math.imul(n + 1, 2654435761) >>> 0).toString(16).padStart(8, '0').repeat(8)
}

export function seedUser(overrides: Partial<StoredUser> = {}): User {
  const user: StoredUser = {
    id: nextId(),
    email: 'ada@example.com',
    name: 'Ada Lovelace',
    systemRole: authDb.users.length === 0 ? 'admin' : 'user',
    avatarUrl: null,
    githubLinked: false,
    commitCreditOptOut: false,
    password: 'password1',
    ...overrides,
  }
  authDb.users.push(user)
  return toDto(user)
}

/** Seeds a user and signs them in. */
export function signInAs(overrides: Partial<StoredUser> = {}): User {
  const user = seedUser(overrides)
  authDb.currentUserId = user.id
  return user
}

export function seedToken(overrides: Partial<Token> = {}): Token {
  const token: Token = {
    id: nextId(),
    name: 'Deploy script',
    createdAt: '2026-09-01T10:00:00Z',
    lastUsedAt: null,
    expiresAt: null,
    revokedAt: null,
    ...overrides,
  }
  authDb.tokens.push(token)
  return token
}

/** The signed-in mock user, if any. */
export function currentUser(): StoredUser | undefined {
  return authDb.users.find((u) => u.id === authDb.currentUserId)
}

function issueXsrf() {
  authDb.xsrfCounter += 1
  authDb.validXsrf = `xsrf-${String(authDb.xsrfCounter)}`
  document.cookie = `${XSRF_COOKIE}=${authDb.validXsrf}; path=/`
}

export const unauthenticated = () => problem(401, 'UNAUTHENTICATED', 'Sign in to continue.')

/** Cookie-authenticated mutations need a valid X-XSRF-TOKEN (as the real API). */
export function antiforgeryFailure(request: Request) {
  if (authDb.currentUserId && request.headers.get(XSRF_HEADER) !== authDb.validXsrf) {
    return problem(403, 'ANTIFORGERY', 'The request is missing a valid antiforgery token.')
  }
  return null
}

export const authHandlers = [
  http.get('*/api/auth/antiforgery', () => {
    issueXsrf()
    return new HttpResponse(null, { status: 204 })
  }),

  http.get('*/api/auth/providers', () => HttpResponse.json<Schemas['AuthProvidersDto']>({
      github: authDb.githubMode !== 'none',
      githubMode: authDb.githubMode,
      gitlab: authDb.gitlabSignIn,
      bitbucket: authDb.bitbucketSignIn,
      emailVerification: authDb.emailVerification,
      passwordUrl: authDb.passwordUrl,
    })),

  // FR-483: ask for a verification link (202), as AuthEndpoints answers it.
  http.post('*/api/auth/verify-email', ({ request }) => {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    if (user.emailVerified === true || !authDb.emailVerification) {
      return problem(409, 'CONFLICT', user.emailVerified === true ? 'The email is already verified.' : 'Email is not configured.')
    }
    const sent = authDb.verificationRequests.get(user.id) ?? 0
    if (sent >= VERIFICATION_LINKS_PER_DAY) {
      return problem(429, 'RATE_LIMITED', 'Too many verification links today.')
    }
    authDb.verificationRequests.set(user.id, sent + 1)
    return new HttpResponse(null, { status: 202 })
  }),

  // FR-483, D-1.0.0-61: confirm a link's token (anonymous): 204, 404 unknown, 410 LINK_USED / LINK_EXPIRED.
  http.post('*/api/auth/verify-email/confirm', async ({ request }) => {
    const body = (await request.json()) as Schemas['ConfirmEmailVerificationRequest']
    const link = body.token ? authDb.verificationTokens.get(body.token) : undefined
    if (!link) {
      return problem(404, 'NOT_FOUND', 'The verification link was not found.')
    }
    if (link.state === 'used') {
      return problem(410, 'LINK_USED', 'The verification link was already used.')
    }
    if (link.state === 'expired') {
      return problem(410, 'LINK_EXPIRED', 'The verification link has expired.')
    }
    link.state = 'used'
    const user = authDb.users.find((u) => u.id === link.userId)
    if (user) {
      user.emailVerified = true
    }
    return new HttpResponse(null, { status: 204 })
  }),

  http.get('*/api/auth/me', () => {
    const user = currentUser()
    return user ? HttpResponse.json<User>(toDto(user)) : unauthenticated()
  }),

  http.patch('*/api/auth/me', async ({ request }) => {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const body = (await request.json()) as Schemas['UpdateCurrentUserRequest']
    const name = body.name ?? null
    const optOut = body.commitCreditOptOut ?? null
    if (name === null && optOut === null) {
      return problem(400, 'VALIDATION', 'Give a name or say whether to credit you on commits.')
    }
    if (name !== null) {
      const error = displayNameError(name)
      if (error) {
        return problem(400, 'VALIDATION', error, { errors: { name: [error] } })
      }
      user.name = name.trim()
    }
    if (optOut !== null) {
      user.commitCreditOptOut = optOut
    }
    return HttpResponse.json<User>(toDto(user))
  }),

  // FR-589: upload a picture (multipart, part `file`); 10 per window. The outcome is staged by the test
  // (`nextAvatarRejection`): jsdom sends the parts empty, so the bytes can't be checked here.
  http.put('*/api/me/avatar', ({ request }) => {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const uploads = authDb.avatarUploads.get(user.id) ?? 0
    if (uploads >= AVATAR_UPLOADS_PER_WINDOW) {
      return problem(429, 'RATE_LIMITED', 'Too many picture uploads. Try again later.')
    }
    authDb.avatarUploads.set(user.id, uploads + 1)
    const contentType = request.headers.get('Content-Type') ?? ''
    if (!contentType.startsWith('multipart/form-data')) {
      return problem(400, 'AVATAR_INVALID', 'Choose a picture to upload.', { reason: 'empty' })
    }
    const rejection = authDb.nextAvatarRejection
    if (rejection) {
      authDb.nextAvatarRejection = null
      return problem(400, 'AVATAR_INVALID', 'The picture was refused.', { reason: rejection })
    }
    user.avatarUrl = `/api/avatars/${mockHash(uploads)}`
    return HttpResponse.json<User>(toDto(user))
  }),

  http.delete('*/api/me/avatar', ({ request }) => {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    user.avatarUrl = null
    return HttpResponse.json<User>(toDto(user))
  }),

  // FR-590: the signed-in user's preferences (defaults until saved).
  http.get('*/api/me/preferences', () => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const stored = authDb.preferences.get(user.id)
    return HttpResponse.json<Schemas['UserPreferencesDto']>(
      stored ? { ...stored, updatedAt: stored.updatedAt ?? PREFERENCES_SAVED_AT } : DEFAULT_PREFERENCES,
    )
  }),

  http.put('*/api/me/preferences', async ({ request }) => {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const body = (await request.json()) as Schemas['UpdateUserPreferencesRequest']
    authDb.preferenceWrites.push(body)
    const zone = body.timeZone ?? null
    if (!body.theme || !body.timelineVerbosity || (zone !== null && zone !== '' && !TIME_ZONE.test(zone))) {
      return problem(400, 'VALIDATION', 'One or more preferences are invalid.')
    }
    const saved = {
      theme: body.theme,
      timelineVerbosity: body.timelineVerbosity,
      timeZone: zone === '' ? null : zone,
      updatedAt: new Date().toISOString(),
    }
    authDb.preferences.set(user.id, saved)
    return HttpResponse.json<Schemas['UserPreferencesDto']>(saved)
  }),

  http.post('*/api/auth/logout', ({ request }) => {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    authDb.currentUserId = null
    issueXsrf()
    // FR-536: the auth host's end-session URL, which the web app navigates to.
    return HttpResponse.json<Schemas['LogoutResponse']>({ endSessionUrl: END_SESSION_URL })
  }),

  http.get('*/api/me/tokens', () =>
    currentUser() ? HttpResponse.json<Token[]>(authDb.tokens) : unauthenticated(),
  ),

  http.post('*/api/me/tokens', async ({ request }) => {
    if (!currentUser()) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const body = (await request.json()) as Schemas['CreateApiTokenRequest']
    const token = seedToken({ name: body.name, expiresAt: body.expiresAt ?? null, createdAt: new Date().toISOString() })
    return HttpResponse.json<Schemas['CreatedApiTokenDto']>(
      { id: token.id, name: token.name, expiresAt: token.expiresAt, token: 'tevrin_pat_' + 'x'.repeat(43) },
      { status: 201 },
    )
  }),

  http.delete('*/api/me/tokens/:id', ({ request, params }) => {
    if (!currentUser()) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const token = authDb.tokens.find((t) => t.id === params.id)
    if (!token) {
      return problem(404, 'NOT_FOUND', 'The token was not found.')
    }
    token.revokedAt = new Date().toISOString()
    return new HttpResponse(null, { status: 204 })
  }),
]
