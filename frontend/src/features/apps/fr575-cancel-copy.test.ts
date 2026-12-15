import { describe, expect, it } from 'vitest'

import { CANCEL_RUN_CONSEQUENCES } from './app-run-controls'

describe('FR-575: Cancel run says what happens to work in progress', () => {
  it('FR575_cancel_copy: worded from the engine’s cancel (EngineRunControl.CancelAsync)', () => {
    expect(CANCEL_RUN_CONSEQUENCES).toContain('pending gates and queued stages are cancelled')
    expect(CANCEL_RUN_CONSEQUENCES).toContain('a tool call waiting for approval is never run')
    expect(CANCEL_RUN_CONSEQUENCES).toContain('A stage that is already working isn’t interrupted')
    expect(CANCEL_RUN_CONSEQUENCES).toContain('Artifacts made so far are kept')
  })
})
