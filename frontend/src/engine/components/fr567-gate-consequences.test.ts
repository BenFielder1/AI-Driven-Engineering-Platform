import { describe, expect, it } from 'vitest'

import { jobApplicationDefinition } from '../../mocks/handlers/careers'
import { graphFromDefinition } from '../../mocks/handlers/pipeline-graph'
import { fixtureReviewDefinition, impulseCoachDefinition } from '../../mocks/handlers/pipeline-definitions'
import type { RunGate } from '../api/types'
import { ENDS_REJECTED, gateConsequences } from './gate-consequences'

type GateInput = Pick<RunGate, 'type' | 'stageId' | 'payload'>
const gate = (g: Partial<GateInput> & Pick<GateInput, 'type'>): GateInput => ({ stageId: null, ...g })
const words = (g: GateInput, graph = graphFromDefinition(jobApplicationDefinition)) =>
  Object.fromEntries((gateConsequences(g, graph) ?? []).map((c) => [c.action, c.text]))

describe('FR-567: what each choice on an engine gate does, from the definition graph', () => {
  it('FR567_acceptance: a gate whose approve edge leads to "Track the application" says Approve starts it', () => {
    const c = words(gate({ type: 'application_approval', stageId: 'review' }))
    expect(c.Approve).toBe('Approve starts “Track the application”.')
  })

  it('FR567_stage_gate_reject_rework: Reject names the rework stage and its cap', () => {
    const c = words(gate({ type: 'application_approval', stageId: 'review' }))
    expect(c.Reject).toBe('Reject sends the run back to “Tailor the CV” for rework. Once “Tailor the CV” has run 3 times, a rejection ends the run.')
  })

  it('FR567_stage_gate_no_on_reject: without a reject edge the run ends as rejected', () => {
    const c = words(gate({ type: 'plan_approval', stageId: 'review' }), graphFromDefinition(impulseCoachDefinition))
    expect(c.Approve).toBe('Approve starts “Write”.')
    expect(c.Reject).toBe(ENDS_REJECTED)
  })

  it('FR567_entry_gate_on_agent_stage: approving starts the gated stage itself', () => {
    const c = words(gate({ type: 'report_approval', stageId: 'summarise' }), graphFromDefinition(fixtureReviewDefinition))
    expect(c.Approve).toBe('Approve starts “Summarise”.')
    expect(c.Reject).toBe(ENDS_REJECTED)
  })

  it('FR567_gate_found_by_type: a gate without a stage id is placed by its type', () => {
    expect(words(gate({ type: 'application_approval' })).Approve).toBe('Approve starts “Track the application”.')
  })

  it('FR567_escalation: Approve runs the stage again; Reject ends the run', () => {
    const c = words(gate({ type: 'escalation', stageId: 'tailor' }))
    expect(c.Approve).toBe('Approve runs “Tailor the CV” again.')
    expect(c.Reject).toBe(ENDS_REJECTED)
  })

  it('FR567_tool_approval: the call runs once, or the agent is told it was denied', () => {
    const c = words(gate({ type: 'tool_approval', stageId: 'tailor', payload: { kind: 'tool_call', tool: 'files.delete' } }))
    expect(c.Approve).toBe('Approve runs this tool call once, and the agent carries on.')
    expect(c.Reject).toMatch(/^Reject tells the agent the call was denied/)
  })

  it('FR567_external_action: sends once; Reject follows on_reject or fails the stage', () => {
    const withRework = words(gate({ type: 'external_action', stageId: 'review', payload: { kind: 'external_handler' } }))
    expect(withRework.Approve).toBe('Approve sends exactly this payload, once.')
    expect(withRework.Reject).toBe('Reject sends nothing and takes the run back to “Tailor the CV”.')
    const without = words(gate({ type: 'external_action', stageId: 'render', payload: { kind: 'external_handler' } }))
    expect(without.Reject).toBe('Reject sends nothing, and “Render the application” fails. The run stays open, so the stage can be retried.')
  })

  it('FR567_variant_select: picking makes the variant the output and the next stage starts', () => {
    const c = words(gate({ type: 'variant_select', stageId: 'letter', payload: { kind: 'variant_select' } }))
    expect(c.Pick).toBe('Picking a variant makes it the output of “Write the cover letter”, and “Render the application” starts.')
    expect(c.Reject).toBe(ENDS_REJECTED)
  })

  it('FR567_last_gate_finishes_the_run: a gate-only stage leading to the end says so', () => {
    const graph = graphFromDefinition({
      ...impulseCoachDefinition,
      stages: impulseCoachDefinition.stages.filter((s) => s.id !== 'write').map((s) => (s.id === 'review' ? { ...s, transitions: [] } : s)),
    })
    expect(words(gate({ type: 'plan_approval', stageId: 'review' }), graph).Approve).toBe('Approve finishes the run.')
  })

  it('FR567_graph_not_loaded: no consequences rather than a guess', () => {
    expect(gateConsequences(gate({ type: 'application_approval', stageId: 'review' }), undefined)).toBeNull()
  })
})
