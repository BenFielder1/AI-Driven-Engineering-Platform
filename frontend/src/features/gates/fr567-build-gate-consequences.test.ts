import { describe, expect, it } from 'vitest'

import { buildGateConsequences } from './gate-effects'

const words = (type: Parameters<typeof buildGateConsequences>[0]['type'], escalationReason: Parameters<typeof buildGateConsequences>[0]['escalationReason'] = null) =>
  buildGateConsequences({ type, escalationReason }).map((c) => c.text)

describe('FR-567: what each choice on a Build gate does, by the lifecycle’s rules (GateRules)', () => {
  it('FR567_build_spec_approval: Approve moves to Planning; Reject re-runs the Spec generator', () => {
    expect(words('spec_approval')).toEqual([
      'Approve: The project moves to Planning.',
      'Reject: The phase stays the same and the Spec generator runs again with your comment as feedback.',
    ])
  })

  it('FR567_build_plan_approval: Approve moves to Execution; Reject re-runs the Plan generator', () => {
    expect(words('plan_approval')).toEqual([
      'Approve: The project moves to Execution.',
      'Reject: The phase stays the same and the Plan generator runs again with your comment as feedback.',
    ])
  })

  it('FR567_build_pre_release: Approve starts the release; Reject keeps the phase', () => {
    expect(words('pre_release')).toEqual([
      'Approve: The project moves to Release and the release starts.',
      'Reject: The phase stays the same and the release doesn’t start.',
    ])
  })

  it('FR567_build_escalation: Continue, Roll back and Accept, each with what it does', () => {
    expect(buildGateConsequences({ type: 'escalation', escalationReason: null }).map((c) => c.action)).toEqual(['Continue', 'Roll back', 'Accept'])
  })

  it('FR567_build_blocked_step: a blocked step’s escalation offers only Continue (retry) and Roll back', () => {
    const c = words('escalation', 'step_blocked')
    expect(c).toHaveLength(2)
    expect(c[0]).toMatch(/^Continue: Retry the blocked step/)
    expect(c[1]).toMatch(/^Roll back: /)
  })
})
