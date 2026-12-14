import { renderHook } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import type { TimelineItem } from '../api/types'
import { definitionLabels } from '../labels'
import { jobApplicationDefinition } from '../../mocks/handlers/careers'
import {
  announceArrivals,
  filterEntries,
  inSummary,
  isFailure,
  lastFailedEntry,
  latestOfStage,
  stageAgentKey,
  stageFailureFacts,
} from './timeline-model'
import { useNewEntriesAnnouncement } from './use-new-entries'

const labels = definitionLabels(jobApplicationDefinition)
let n = 0
const item = (fields: Partial<TimelineItem> & Pick<TimelineItem, 'kind'>): TimelineItem => ({
  id: `t${String((n += 1))}`,
  at: `2026-12-01T10:${String(n).padStart(2, '0')}:00Z`,
  ...fields,
})

const gateRaised = item({ kind: 'gate_created', stageId: 'review', gateType: 'application_approval', gateStatus: 'pending' })
const entries: TimelineItem[] = [
  item({ kind: 'stage_entered', stageId: 'scout', iteration: 1 }),
  item({ kind: 'agent_run', stageId: 'scout', agentKey: 'job-scout', agentRunStatus: 'succeeded' }),
  item({ kind: 'transition', fromStage: 'score', toStage: 'tailor' }),
  item({ kind: 'stage_entered', stageId: 'tailor', iteration: 1 }),
  item({ kind: 'agent_run', stageId: 'tailor', agentKey: 'cv-tailor', agentRunStatus: 'succeeded' }),
  item({ kind: 'artifact_version', stageId: 'tailor', artifactKey: 'tailored_cv', artifactVersion: 1 }),
  gateRaised,
]

describe('FR-570: the timeline filters, verbosity and current step', () => {
  it('FR570_stage_filter: a stage shows only its own entries (and transitions into or out of it)', () => {
    const tailor = filterEntries(entries, { category: null, stageId: 'tailor', verbosity: 'detailed' })
    expect(tailor.map((i) => i.kind)).toEqual(['transition', 'stage_entered', 'agent_run', 'artifact_version'])
    expect(filterEntries(entries, { category: null, stageId: null, verbosity: 'detailed' })).toHaveLength(entries.length)
  })

  it('FR570_kind_filter: by stage, agent run, gate, artefact version and failure', () => {
    const kinds = (category: Parameters<typeof filterEntries>[1]['category']) =>
      filterEntries(entries, { category, stageId: null, verbosity: 'detailed' }).map((i) => i.kind)
    expect(kinds('stage')).toEqual(['stage_entered', 'transition', 'stage_entered'])
    expect(kinds('agent')).toEqual(['agent_run', 'agent_run'])
    expect(kinds('gate')).toEqual(['gate_created'])
    expect(kinds('artifact')).toEqual(['artifact_version'])
    expect(kinds('failure')).toEqual([])
  })

  it('FR570_verbosity: Summary keeps stage entries, gates, artefact versions and failures; Detailed everything', () => {
    const failedRun = item({ kind: 'agent_run', stageId: 'tailor', agentRunStatus: 'failed', error: 'PROVIDER_ERROR: 529' })
    const all = [...entries, failedRun]
    const summary = filterEntries(all, { category: null, stageId: null, verbosity: 'summary' })
    expect(summary.map((i) => i.kind)).toEqual(['stage_entered', 'stage_entered', 'artifact_version', 'gate_created', 'agent_run'])
    expect(inSummary(failedRun)).toBe(true)
    expect(isFailure(failedRun)).toBe(true)
    expect(filterEntries(all, { category: null, stageId: null, verbosity: 'detailed' })).toHaveLength(all.length)
  })

  it('FR570_current_step: the newest entry of the current stage (not a transition)', () => {
    expect(latestOfStage(entries, 'tailor')?.kind).toBe('artifact_version')
    expect(latestOfStage(entries, 'track')).toBeUndefined()
  })

  it('FR570_live_announcement: names gates raised and failures', () => {
    const failed = item({ kind: 'stage_entered', stageId: 'tailor', error: 'PROVIDER_ERROR: 529' })
    expect(announceArrivals([gateRaised, failed], definitionLabels(jobApplicationDefinition, [])))
      .toBe('Gate raised: Application approval. “Tailor the CV” failed.')
    expect(announceArrivals(entries.slice(0, 2), labels)).toBe('')
  })
})

describe('FR-571: what Tevrin did about a failed stage', () => {
  const failedEntry = item({ kind: 'stage_entered', stageId: 'tailor', iteration: 2, error: 'PROVIDER_ERROR: 529 overloaded' })
  const attempts = [1, 2, 3].map(() => item({ kind: 'agent_run', stageId: 'tailor', agentKey: 'cv-tailor', agentRunStatus: 'failed', error: 'PROVIDER_ERROR: 529 overloaded' }))
  // FR-350: a validator agent in the stage (its runs aren't the stage's attempts).
  const validator = item({ kind: 'agent_run', stageId: 'tailor', agentKey: 'cv-fact-checker', agentRunStatus: 'succeeded' })
  const items = [...entries, failedEntry, ...attempts.slice(0, 1), validator, ...attempts.slice(1)]
  const index = items.indexOf(failedEntry)
  const tailor = { agentKey: stageAgentKey(jobApplicationDefinition, 'tailor'), complete: true }

  it('FR571_tried_3_times_then_stopped: a stage that failed after three attempts stopped the run there', () => {
    expect(tailor.agentKey).toBe('cv-tailor')
    const facts = stageFailureFacts(items, index, { status: 'failed', currentStage: 'tailor' }, labels, tailor)
    expect(facts).toEqual({ attempts: 3, stoppedRun: true, did: 'Tried 3 times, then stopped the run at “Tailor the CV”.', code: 'PROVIDER_ERROR' })
    expect(lastFailedEntry(items, 'tailor')).toBe(index)
  })

  it('FR571_validator_runs_are_not_attempts: only the stage’s own agent counts', () => {
    const facts = stageFailureFacts(items, index, { status: 'failed', currentStage: 'tailor' }, labels, tailor)
    expect(facts.attempts).toBe(3)
    // While the definition is unknown, no count is claimed.
    expect(stageFailureFacts(items, index, { status: 'failed', currentStage: 'tailor' }, labels, { agentKey: undefined, complete: true }).did).toBeNull()
  })

  it('FR571_partial_timeline_claims_nothing: with later pages unloaded, neither the count nor the stop is stated', () => {
    const partial = stageFailureFacts(items, index, { status: 'failed', currentStage: 'tailor' }, labels, { ...tailor, complete: false })
    expect(partial).toEqual({ attempts: 0, stoppedRun: false, did: null, code: 'PROVIDER_ERROR' })
    // A later entry of the stage in the loaded pages closes the count, even with more pages to come.
    const reentered = [...items, item({ kind: 'stage_entered', stageId: 'tailor', iteration: 3 })]
    expect(stageFailureFacts(reentered, index, { status: 'failed', currentStage: 'tailor' }, labels, { ...tailor, complete: false }).did).toBe('Tried 3 times.')
  })

  it('FR571_only_what_is_true: an open run says only the attempts; a later entry of the stage means it didn’t stop there', () => {
    expect(stageFailureFacts(items, index, { status: 'running', currentStage: 'tailor' }, labels, tailor).did).toBe('Tried 3 times.')
    const reentered = [...items, item({ kind: 'stage_entered', stageId: 'tailor', iteration: 3 })]
    expect(stageFailureFacts(reentered, index, { status: 'failed', currentStage: 'tailor' }, labels, tailor).stoppedRun).toBe(false)
    // The stage's latest failed entry, even when a later entry of it has no error.
    expect(lastFailedEntry(reentered, 'tailor')).toBe(index)
    // A handler stage has no agent attempts: only that the run stopped there.
    const handler = [item({ kind: 'stage_entered', stageId: 'score', error: 'FORMULA_EVAL: x' })]
    const score = { agentKey: stageAgentKey(jobApplicationDefinition, 'score'), complete: true }
    expect(score.agentKey).toBeNull()
    expect(stageFailureFacts(handler, 0, { status: 'failed', currentStage: 'score' }, labels, score).did).toBe('Stopped the run at “Score the fit”.')
    expect(stageFailureFacts(handler, 0, { status: 'running', currentStage: 'track' }, labels, score).did).toBeNull()
  })
})

describe('FR-570: the polite live region', () => {
  it('FR570_live_region_names_gates_and_failures: live arrivals are counted, then named', () => {
    const items = [...entries.slice(0, 2)]
    const { result, rerender } = renderHook(({ count }: { count: number }) =>
      useNewEntriesAnnouncement(count, true, (from) => announceArrivals(items.slice(from), labels)),
    { initialProps: { count: items.length } })
    expect(result.current.announcement).toBe('')
    items.push(gateRaised)
    rerender({ count: items.length })
    expect(result.current.announcement).toBe('1 new timeline entry. Gate raised: Application approval.')
  })

  it('FR570_page_growth_is_not_announced: entries a fetched page adds aren’t new; arrivals at the head are', () => {
    const { result, rerender } = renderHook(({ count, pages }: { count: number; pages: number }) => useNewEntriesAnnouncement(count, true, undefined, pages), {
      initialProps: { count: 50, pages: 1 },
    })
    rerender({ count: 100, pages: 2 })
    expect(result.current.announcement).toBe('')
    rerender({ count: 101, pages: 2 })
    expect(result.current.announcement).toBe('1 new timeline entry')
  })
})
