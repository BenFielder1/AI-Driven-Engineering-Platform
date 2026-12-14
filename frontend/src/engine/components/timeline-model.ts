import { useState } from 'react'

import type { PipelineDefinition, PipelineRun, TimelineItem } from '../api/types'
import type { DefinitionLabels } from '../labels'
import { stageErrorCode } from '../timeline-text'

/**
 * FR-570: the run timeline's filters, verbosity and pinned current step, and FR-571's "what Tevrin did" for a failed
 * stage, all worked out from the timeline entries the API returns (pure, unit-tested).
 */

/** The kinds a user filters by. A failure is any entry that records one (a stage error, a failed agent run). */
export type EntryCategory = 'stage' | 'agent' | 'gate' | 'artifact' | 'failure'

export const entryCategories = ['stage', 'agent', 'gate', 'artifact', 'failure'] as const satisfies readonly EntryCategory[]

export const entryCategoryLabels: Record<EntryCategory, string> = {
  stage: 'Stages',
  agent: 'Agent runs',
  gate: 'Gates',
  artifact: 'Artifact versions',
  failure: 'Failures',
}

/** Whether an entry records a failure: a stage entry with an error, or an agent run that failed or has an error. */
export function isFailure(item: TimelineItem): boolean {
  if (item.kind === 'stage_entered') {
    return Boolean(item.error?.trim())
  }
  if (item.kind === 'agent_run') {
    return item.agentRunStatus === 'failed' || Boolean(item.error?.trim())
  }
  return false
}

export function inCategory(item: TimelineItem, category: EntryCategory): boolean {
  switch (category) {
    case 'stage':
      return item.kind === 'stage_entered' || item.kind === 'transition'
    case 'agent':
      return item.kind === 'agent_run'
    case 'gate':
      return item.kind === 'gate_created' || item.kind === 'gate_decided'
    case 'artifact':
      return item.kind === 'artifact_version'
    case 'failure':
      return isFailure(item)
  }
}

/** Whether an entry belongs to a stage: its own stage, or a transition into or out of it. */
export function inStage(item: TimelineItem, stageId: string): boolean {
  return item.stageId === stageId || (item.kind === 'transition' && (item.fromStage === stageId || item.toStage === stageId))
}

/** Summary shows stage entries, gates, artefact versions and failures; Detailed shows everything. */
export type Verbosity = 'summary' | 'detailed'

export function inSummary(item: TimelineItem): boolean {
  return (
    item.kind === 'stage_entered' ||
    item.kind === 'gate_created' ||
    item.kind === 'gate_decided' ||
    item.kind === 'artifact_version' ||
    isFailure(item)
  )
}

export interface TimelineFilter {
  category: EntryCategory | null
  stageId: string | null
  verbosity: Verbosity
}

export function filterEntries(items: readonly TimelineItem[], filter: TimelineFilter): TimelineItem[] {
  return items.filter(
    (item) =>
      (filter.verbosity === 'detailed' || inSummary(item)) &&
      (filter.category === null || inCategory(item, filter.category)) &&
      (filter.stageId === null || inStage(item, filter.stageId)),
  )
}

/** FR-570: the verbosity, remembered per browser profile (the user's own storage), like the theme (`tevrin.theme`). */
export const TIMELINE_VERBOSITY_STORAGE_KEY = 'tevrin.engine.timeline-verbosity'

function readVerbosity(): Verbosity {
  try {
    return globalThis.localStorage.getItem(TIMELINE_VERBOSITY_STORAGE_KEY) === 'summary' ? 'summary' : 'detailed'
  } catch {
    return 'detailed'
  }
}

export function useVerbosity(): [Verbosity, (next: Verbosity) => void] {
  const [verbosity, setVerbosity] = useState<Verbosity>(readVerbosity)
  const choose = (next: Verbosity) => {
    try {
      globalThis.localStorage.setItem(TIMELINE_VERBOSITY_STORAGE_KEY, next)
    } catch {
      // Storage unavailable: the choice lasts for this page only.
    }
    setVerbosity(next)
  }
  return [verbosity, choose]
}

/** The newest entry of the run's current stage (the pinned current step's last event), if the loaded pages have one. */
export function latestOfStage(items: readonly TimelineItem[], stageId: string): TimelineItem | undefined {
  for (let i = items.length - 1; i >= 0; i--) {
    const item = items[i]
    if (item && inStage(item, stageId) && item.kind !== 'transition') {
      return item
    }
  }
  return undefined
}

const quoted = (title: string) => `“${title}”`

/** The same branch and map item (absent and null alike). */
const sameExecution = (a: TimelineItem, b: TimelineItem | undefined) =>
  (a.branch ?? null) === (b?.branch ?? null) && (a.itemIndex ?? null) === (b?.itemIndex ?? null)

/** FR-571: what Tevrin did about a failed stage entry, from the entries after it. */
export interface StageFailureFacts {
  /** The agent's attempts in that stage entry (0 for a stage no agent runs, such as a handler). */
  attempts: number
  /** The run failed in this stage, on this entry. */
  stoppedRun: boolean
  /** "Tried 3 times, then stopped the run at “Tailor the CV”." or null when the data shows nothing. */
  did: string | null
  /** The errorCode at the front of the recorded error, when Tevrin knows it. */
  code: string | null
}

/** What `stageFailureFacts` needs to know beyond the entries. */
export interface StageFailureContext {
  /**
   * The stage's own agent (its definition's `agentKey`; null for a stage no agent runs). Only its runs are attempts: a
   * validator agent's runs in the stage (FR-350) aren't. Undefined while the definition is unknown: no count is claimed.
   */
  agentKey: string | null | undefined
  /** Every entry after `index` is loaded (no further page): only then can the last entry's count and stop be stated. */
  complete: boolean
}

/**
 * FR-571: for the stage entry at `index` (a `stage_entered` with an error), how many times the stage's own agent ran in
 * that entry and whether the run stopped there (the run failed, at this stage, and no later entry of it exists). Only
 * what the loaded entries prove: with later pages still unloaded and no later entry of the stage in sight, nothing.
 */
export function stageFailureFacts(
  items: readonly TimelineItem[],
  index: number,
  run: Pick<PipelineRun, 'status' | 'currentStage'> | undefined,
  labels: DefinitionLabels,
  context: StageFailureContext,
): StageFailureFacts {
  const entry = items[index]
  const stageId = entry?.stageId ?? null
  let attempts = 0
  let later = false
  for (let i = index + 1; i < items.length && stageId; i++) {
    const item = items[i]
    if (!item) {
      continue
    }
    if (item.kind === 'stage_entered' && item.stageId === stageId && sameExecution(item, entry)) {
      later = true
      break
    }
    if (
      item.kind === 'agent_run' &&
      item.stageId === stageId &&
      item.turnIndex == null &&
      context.agentKey != null &&
      item.agentKey === context.agentKey &&
      sameExecution(item, entry)
    ) {
      attempts += 1
    }
  }
  const code = stageErrorCode(entry?.error)
  // The entry's attempts are all known once a later entry of the stage is loaded, or every page is.
  const known = later || context.complete
  if (!known || context.agentKey === undefined) {
    return { attempts: 0, stoppedRun: false, did: null, code }
  }
  const stoppedRun = Boolean(stageId) && !later && run?.status === 'failed' && run.currentStage === stageId
  const stage = quoted(labels.stage(stageId))
  const tried = attempts === 0 ? null : attempts === 1 ? 'Tried once' : `Tried ${String(attempts)} times`
  let did: string | null = null
  if (tried && stoppedRun) {
    did = `${tried}, then stopped the run at ${stage}.`
  } else if (tried) {
    did = `${tried}.`
  } else if (stoppedRun) {
    did = `Stopped the run at ${stage}.`
  }
  return { attempts, stoppedRun, did, code }
}

/** The index of the stage's newest entry that failed (has an error), or -1. */
export function lastFailedEntry(items: readonly TimelineItem[], stageId: string): number {
  for (let i = items.length - 1; i >= 0; i--) {
    const item = items[i]
    if (item?.kind === 'stage_entered' && item.stageId === stageId && item.error?.trim()) {
      return i
    }
  }
  return -1
}

/** The stage's own agent from the definition (`null` for a stage no agent runs; undefined until it loads). */
export function stageAgentKey(definition: PipelineDefinition | undefined, stageId: string | null | undefined): string | null | undefined {
  if (!definition || !stageId) {
    return undefined
  }
  const stage = definition.stages.flatMap((s) => [s, ...(s.branches ?? []).flatMap((b) => b.stages)]).find((s) => s.id === stageId)
  return stage ? (stage.agentKey ?? null) : undefined
}

/**
 * FR-570: the polite announcement for entries that arrived live: gates raised and failures by name, after the count
 * ("1 new timeline entry. Gate raised: Review. “Draft” failed.").
 */
export function announceArrivals(arrived: readonly TimelineItem[], labels: DefinitionLabels): string {
  const parts: string[] = []
  for (const item of arrived) {
    if (item.kind === 'gate_created') {
      parts.push(`Gate raised: ${labels.gate(item.gateId, item.gateType)}.`)
    } else if (isFailure(item)) {
      parts.push(`${quoted(labels.stage(item.stageId))} failed.`)
    }
  }
  return parts.join(' ')
}
