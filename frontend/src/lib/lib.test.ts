import { describe, expect, it } from 'vitest'

import { formatRelativeTime } from '../features/projects/labels'
import {
  ApiError,
  contextualErrorMessages,
  errorCodes,
  errorMessage,
  errorMessages,
  errorReasons,
  rollbackBlockedMessages,
  ruleDiagnosticMessage,
  ruleTestErrorMessage,
  toApiError,
} from './errors'
import { canInProject, canViewAdmin, isWriter, projectCapabilities } from './permissions'
import { safeReturnUrl } from './return-url'

// The backend's error-code list, read at test time so the two sides can't drift (CLAUDE.md rule 4).
const errorCodesSource = Object.values(
  import.meta.glob<string>('../../../backend/src/Tevrin.Domain/Common/ErrorCodes.cs', {
    query: '?raw',
    import: 'default',
    eager: true,
  }),
)[0]

// FR-434: the engine's codes are declared in the engine domain; ErrorCodes.cs re-exports them by name.
const engineCodesSource = Object.values(
  import.meta.glob<string>('../../../backend/src/Tevrin.Engine.Domain/Common/EngineErrorCodes.cs', {
    query: '?raw',
    import: 'default',
    eager: true,
  }),
)[0]

// SPEC §6 (0.9.0): the market data stage error codes live in the engine domain, shared by both market desks.
const marketDataCodesSource = Object.values(
  import.meta.glob<string>('../../../backend/src/Tevrin.Engine.Domain/Common/MarketDataErrorCodes.cs', {
    query: '?raw',
    import: 'default',
    eager: true,
  }),
)[0]

// FR-635: declared beside its rule (PlanStepFields.OneAtATimeCode), not in ErrorCodes.cs.
const planCodes = ['PLAN_ONE_STEP_AT_A_TIME']

describe('errors.ts', () => {
  it('maps every endpoint and run errorCode from ErrorCodes.cs (and the engine codes it re-exports) to copy', () => {
    expect(errorCodesSource).toBeDefined()
    const source = (errorCodesSource ?? '').split('public static class Guardian')[0] ?? ''
    const literalCodes = [...source.matchAll(/public const string \w+ = "([A-Z_]+)";/g)].map((m) => m[1])
    // FR-434: `public const string X = EngineErrorCodes.Y;` resolves to Y's literal in EngineErrorCodes.cs.
    expect(engineCodesSource).toBeDefined()
    const engineCodes = new Map(
      [...(engineCodesSource ?? '').matchAll(/public const string (\w+) = "([A-Z_]+)";/g)].map((m) => [m[1], m[2]]),
    )
    const reExports = [...source.matchAll(/public const string \w+ = EngineErrorCodes\.(\w+);/g)].map((m) => m[1] ?? '')
    const resolved = reExports.map((name) => engineCodes.get(name))
    // Every engine code is re-exported, so adding one to EngineErrorCodes.cs needs no change here.
    expect(reExports).toHaveLength(engineCodes.size)
    expect(resolved.filter((code) => code === undefined)).toEqual([])
    const backendCodes = [...literalCodes, ...resolved]
    expect(backendCodes.length).toBeGreaterThan(20)
    expect(new Set(backendCodes).size).toBe(backendCodes.length)
    expect(marketDataCodesSource).toBeDefined()
    const marketDataCodes = [
      ...(marketDataCodesSource ?? '').matchAll(/public const string \w+ = "([A-Z_]+)";/g),
    ].map((m) => m[1])
    expect(marketDataCodes).toHaveLength(2)
    expect([...errorCodes].sort()).toEqual([...backendCodes, ...marketDataCodes, ...planCodes].sort())
  })

  it('normalises ProblemDetails and falls back to the status when errorCode is unknown', () => {
    const fromBody = toApiError({ errorCode: 'EMAIL_TAKEN', title: 'x' }, new Response(null, { status: 409 }))
    expect(fromBody.errorCode).toBe('EMAIL_TAKEN')
    const fromStatus = toApiError(undefined, new Response(null, { status: 404 }))
    expect(fromStatus.errorCode).toBe('NOT_FOUND')
    expect(errorMessage(fromStatus)).toBe(errorMessages.NOT_FOUND)
  })

  it('RATE_LIMITED copy uses Retry-After when present', () => {
    const err = toApiError({ errorCode: 'RATE_LIMITED' }, new Response(null, { status: 429, headers: { 'Retry-After': '1' } }))
    expect(errorMessage(err)).toBe('Too many attempts. Try again in 1 second.')
    expect(errorMessage(new ApiError({ status: 429, errorCode: 'RATE_LIMITED' }))).toBe(errorMessages.RATE_LIMITED)
  })

  it('network failures get connection copy', () => {
    expect(errorMessage(new TypeError('Failed to fetch'))).toMatch(/couldn't reach the server/)
  })

  it('uses a context override when one exists, and the generic copy otherwise (FR-8 add member)', () => {
    const conflict = new ApiError({ status: 409, errorCode: 'CONFLICT' })
    expect(errorMessage(conflict, 'addMember')).toBe(contextualErrorMessages.addMember.CONFLICT)
    expect(errorMessage(conflict)).toBe(errorMessages.CONFLICT)
    expect(errorMessage(new ApiError({ status: 404, errorCode: 'USER_NOT_FOUND' }), 'addMember')).toBe(
      errorMessages.USER_NOT_FOUND,
    )
  })
})

describe('error reasons (FR-11)', () => {
  it('FR-11: PHASE_PRECONDITION_FAILED exposes the ProblemDetails details, falling back to the title', () => {
    const withDetails = toApiError(
      { errorCode: 'PHASE_PRECONDITION_FAILED', title: "Can't enter planning: x", details: ['Spec must be approved.', 42] },
      new Response(null, { status: 409 }),
    )
    expect(errorReasons(withDetails)).toEqual(['Spec must be approved.'])
    const titleOnly = toApiError(
      { errorCode: 'PHASE_PRECONDITION_FAILED', title: "Can't enter planning" },
      new Response(null, { status: 409 }),
    )
    expect(errorReasons(titleOnly)).toEqual(["Can't enter planning"])
    expect(errorReasons(new ApiError({ status: 409, errorCode: 'CONFLICT', details: ['x'] }))).toEqual([])
    expect(errorReasons(new Error('x'))).toEqual([])
  })

  it('FR-50: relative times', () => {
    const now = Date.parse('2026-09-01T12:00:00Z')
    expect(formatRelativeTime('2026-09-01T11:59:30Z', now)).toBe('just now')
    expect(formatRelativeTime('2026-09-01T11:55:00Z', now)).toBe('5 minutes ago')
    expect(formatRelativeTime('2026-08-31T12:00:00Z', now)).toBe('yesterday')
  })
})

describe('rule diagnostics (FR-511–FR-514)', () => {
  it('FR514: maps every rule diagnostic the Rules editor shows, and leaves other codes to the API message', () => {
    for (const code of ['FORMULA_SYNTAX', 'FORMULA_UNKNOWN_NAME', 'DEF_RULE_INPUT', 'RULE_EXAMPLE_FAILED', 'DEF_PARSE']) {
      expect(ruleDiagnosticMessage(code)).toMatch(/\w/)
    }
    expect(ruleDiagnosticMessage('CANVAS_START')).toBeNull()
    // FORMULA_EVAL and FORMULA_LIMIT are run-time codes with errorCode copy.
    expect(errorMessages.FORMULA_EVAL).toMatch(/Rules page/)
    expect(errorMessages.FORMULA_LIMIT).toMatch(/limit/)
  })

  it('FR516: maps the data source stage errors to the §6 copy', () => {
    expect(errorMessages.FETCH_NOT_FOUND).toBe("The data source didn't find what was asked for.")
    expect(errorMessages.FETCH_UNAVAILABLE).toBe("The data source couldn't be reached. Retry the stage.")
  })

  it('FR514: a rate-limited rule test names the wait', () => {
    const limited = toApiError({ errorCode: 'RATE_LIMITED' }, new Response(null, { status: 429, headers: { 'Retry-After': '7' } }))
    expect(ruleTestErrorMessage(limited)).toBe("You've run a lot of rule tests in the last minute. Wait 7 seconds, then test again.")
    expect(ruleTestErrorMessage(new ApiError({ status: 400, errorCode: 'VALIDATION' }))).toBe(errorMessages.VALIDATION)
  })
})

describe('permissions.ts (SPEC §2)', () => {
  const admin = { systemRole: 'admin' as const }
  const user = { systemRole: 'user' as const }

  it('FR-3: only admins can view the admin area', () => {
    expect(canViewAdmin(admin)).toBe(true)
    expect(canViewAdmin(user)).toBe(false)
    expect(canViewAdmin(null)).toBe(false)
  })

  it('owners can do everything, contributors write but not decide, viewers only view', () => {
    expect(canInProject(user, 'owner', 'deleteProject')).toBe(true)
    expect(canInProject(user, 'contributor', 'startExecution')).toBe(true)
    expect(canInProject(user, 'contributor', 'decideGates')).toBe(false)
    expect(canInProject(user, 'contributor', 'advancePhase')).toBe(true)
    expect(canInProject(user, 'viewer', 'advancePhase')).toBe(false)
    expect(canInProject(user, 'contributor', 'rollback')).toBe(false)
    expect(canInProject(user, 'viewer', 'view')).toBe(true)
    expect(canInProject(user, 'viewer', 'createDraft')).toBe(false)
    expect(canInProject(user, null, 'view')).toBe(false)
    expect(projectCapabilities.viewer).toEqual(['view'])
  })

  it('admins can do everything on every project', () => {
    expect(canInProject(admin, null, 'deleteProject')).toBe(true)
  })

  it('writers are owners and contributors', () => {
    expect(isWriter('owner')).toBe(true)
    expect(isWriter('contributor')).toBe(true)
    expect(isWriter('viewer')).toBe(false)
  })
})

// FR-207 (amends FR-1): the fallback landing is /home (it was /projects before 0.6.0).
describe('safeReturnUrl', () => {
  it.each([
    ['/account', '/account'],
    ['/build?page=2', '/build?page=2'],
    ['//evil.example.com', '/home'],
    ['/\\evil.example.com', '/home'],
    ['https://evil.example.com', '/home'],
    ['/login', '/home'],
    ['/api/auth/logout', '/home'],
    [undefined, '/home'],
  ])('FR207: %s → %s', (input, expected) => {
    expect(safeReturnUrl(input)).toBe(expected)
  })

  it.each([
    ['/projects/p1/review?cycle=2', '/build/p1/review?cycle=2'],
    ['/projects', '/build'],
    ['/projectsx', '/projectsx'],
  ])('FR528_legacy_links: %s → %s (an older notification or return URL opens the build project directly)', (input, expected) => {
    expect(safeReturnUrl(input)).toBe(expected)
  })

  it('FR45: ROLLBACK_BLOCKED names the release reasons, else the generic copy', () => {
    const blocked = (title: string, details?: string[]) =>
      errorMessage(toApiError({ errorCode: 'ROLLBACK_BLOCKED', title, details }, new Response(null, { status: 409 })), 'rollback')
    expect(blocked('The release was partially applied; retry the release first.')).toBe(
      rollbackBlockedMessages.releasePartiallyApplied,
    )
    expect(blocked('Blocked.', ['reason: release_partially_applied'])).toBe(rollbackBlockedMessages.releasePartiallyApplied)
    expect(blocked('A release is merging and tagging; wait for it to finish.')).toBe(rollbackBlockedMessages.releaseRunning)
    expect(blocked('A step or agent run is in progress; wait for it to finish.')).toBe(errorMessages.ROLLBACK_BLOCKED)
  })
})
