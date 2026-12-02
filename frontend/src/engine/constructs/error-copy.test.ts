import { describe, expect, it } from 'vitest'

import { ApiError, copyForCode, errorMessage, toApiError } from '../../lib/errors'

describe('SOURCE_ARTIFACT_MISSING copy (FR-352, D-0.8.0-19)', () => {
  it('FR363_source_artifact_missing_fills_artifact: the problem reason names the artifact, and no placeholder reaches the screen', () => {
    const named = toApiError({ errorCode: 'SOURCE_ARTIFACT_MISSING', title: 'x', reason: 'Runbook' }, new Response(null, { status: 409 }))
    expect(errorMessage(named)).toBe('Lock a version of Runbook before starting a run.')
    const unnamed = new ApiError({ status: 409, errorCode: 'SOURCE_ARTIFACT_MISSING' })
    expect(errorMessage(unnamed)).toBe('Lock a version of the source artifact before starting a run.')
  })
})

describe('Market data stage errors (FR-408, FR-419, §6)', () => {
  it('FR408_market_data_codes_have_the_spec_copy', () => {
    expect(copyForCode('MARKET_DATA_NOT_FOUND')).toBe("That market or symbol wasn't found.")
    expect(copyForCode('MARKET_DATA_UNAVAILABLE')).toBe(
      "Market data couldn't be loaded. Check the market data settings, then retry the stage.",
    )
  })
})
