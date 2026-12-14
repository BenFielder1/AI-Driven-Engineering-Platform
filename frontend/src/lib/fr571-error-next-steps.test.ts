import { describe, expect, it } from 'vitest'

import { ApiError, errorCodes, errorMessages, errorNextSteps, nextStepFor, nextStepForCode, offlineNextStep } from './errors'

describe('FR-571: every errorCode has a "what you can do" line', () => {
  it('FR571_every_code_has_a_next_step: each code in the copy table has a non-empty line that is not the code', () => {
    expect(Object.keys(errorNextSteps).sort()).toEqual([...errorCodes].sort())
    for (const code of errorCodes) {
      const step = errorNextSteps[code]
      expect(step.trim().length, code).toBeGreaterThan(10)
      expect(step, code).not.toContain(code)
      // The line adds something: it isn't the code's copy again.
      expect(step, code).not.toBe(errorMessages[code])
    }
  })

  it('FR571_next_step_for: the code\'s line; a server error without a code, and a failed request, still get one', () => {
    expect(nextStepForCode('RUN_NOT_ACTIVE')).toBe('Start a new run with Start run.')
    expect(nextStepForCode('SOMETHING_NEW')).toBeNull()
    expect(nextStepFor(new ApiError({ status: 409, errorCode: 'CONFLICT' }))).toBe(errorNextSteps.CONFLICT)
    expect(nextStepFor(new ApiError({ status: 500, errorCode: null }))).toMatch(/^Try again in a moment/)
    expect(nextStepFor(new TypeError('Failed to fetch'))).toBe(offlineNextStep)
  })
})
