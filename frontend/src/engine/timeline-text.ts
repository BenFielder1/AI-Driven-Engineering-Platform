import { copyForCode } from '../lib/errors'
import type { TimelineItem } from './api/types'
import { formatPromptVersion, humanise } from './format'
import { usageFacts } from '../components/shared/run-usage'
import { formatCost, formatDuration, formatNumber } from '../lib/format'
import { agentRunStatusLabels, artifactStatusLabels, branchLabel, followUpLabel, gateStatusText, itemLabel, type DefinitionLabels } from './labels'

/** One timeline entry in words: a one-line title and the facts under it. Labels come from the definition (FR-305). */
export interface EntryText {
  title: string
  facts: string[]
  /** A reason, comment or error to show in full. */
  note: string | null
  /** FR-363: a labelled construct transition (a route back or a veto), shown as a badge. */
  flag?: 'routed' | 'vetoed'
  /**
   * FR-395, D-0.9.0-25: declared outcomes a stage's handler returned that couldn't be recorded, in words. A warning,
   * never a veto.
   */
  warnings?: string[]
  /** §6: a stage entry whose latest job failed: the error code's copy (or the raw text) and its detail. */
  stageError?: { message: string; detail: string | null }
  /**
   * FR-393: the feedback an agent attempt was given: the first line is the cause ("Sent back by …", "Vetoed at …", a
   * gate rejection's wording or anything else), the rest the reason or findings. `vetoCause`: the cause is a veto.
   */
  feedback?: { cause: string; body: string; vetoCause: boolean }
}

/** FR-393, §4.87: an agent run's feedback split into its cause (first line) and the lines after it. */
export function splitFeedback(feedback: string | null | undefined): EntryText['feedback'] {
  if (!feedback?.trim()) {
    return undefined
  }
  const text = feedback.replace(/\r\n/g, '\n').replace(/^\n+/, '')
  const at = text.indexOf('\n')
  const cause = (at < 0 ? text : text.slice(0, at)).trim()
  const body = at < 0 ? '' : text.slice(at + 1).replace(/\s+$/, '')
  return { cause, body, vetoCause: cause.startsWith('Vetoed at ') }
}

/**
 * §6: a failed stage's error (`CODE: detail`) as words: the code's copy as the message and the detail under it, or,
 * for a code without copy (or no code), the raw text as the message.
 */
export function stageErrorText(error: string | null | undefined): { message: string; detail: string | null } | undefined {
  if (!error?.trim()) {
    return undefined
  }
  const at = error.indexOf(':')
  const code = at > 0 ? error.slice(0, at).trim() : null
  const copy = code && /^[A-Z][A-Z0-9_]*$/.test(code) ? copyForCode(code) : null
  if (!copy) {
    return { message: error.trim(), detail: null }
  }
  const detail = error.slice(at + 1).trim()
  return { message: copy, detail: detail === '' ? null : detail }
}

/** FR-571: the known errorCode at the front of a recorded error (`CODE: detail`), or null. */
export function stageErrorCode(error: string | null | undefined): string | null {
  const at = error?.indexOf(':') ?? -1
  const code = error && at > 0 ? error.slice(0, at).trim() : null
  return code && /^[A-Z][A-Z0-9_]*$/.test(code) && copyForCode(code) ? code : null
}

/** D-0.9.0-25: the timeline's skipped-outcome note prefix (`OUTCOME_TARGET_MISSING: <reason>`). */
const OUTCOME_TARGET_MISSING = /^OUTCOME_TARGET_MISSING:\s*/

/** A skipped-outcome note as words: the reason without its code; other notes as they are. */
export function outcomeNoteText(note: string): string {
  return OUTCOME_TARGET_MISSING.test(note) ? note.replace(OUTCOME_TARGET_MISSING, '') : note
}

/** FR-363: the engine's route outcome and transition kind (FR-347, FR-344 `on_veto.to`). */
const ROUTE = 'route'

/** FR-363: the construct labels an entry carries: branch, variant, map item, follow-up and conversation turn. */
function constructFacts(item: TimelineItem): string[] {
  return compact([
    item.branch != null && item.branch !== item.variant && branchLabel(item.branch),
    item.variant != null && item.variant !== item.followUp && `variant ${item.variant}`,
    item.itemIndex != null && itemLabel(item.itemIndex),
    item.followUp != null && followUpLabel(item.followUp),
    item.turnIndex != null && `turn ${String(item.turnIndex)}${item.turnRole ? ` (${item.turnRole})` : ''}`,
  ])
}

const compact = (values: (string | null | undefined | false)[]) => values.filter((v): v is string => Boolean(v))

export function describeEntry(item: TimelineItem, labels: DefinitionLabels): EntryText {
  switch (item.kind) {
    case 'transition':
      return {
        title: `${labels.stage(item.fromStage)} → ${labels.stage(item.toStage)}`,
        facts: compact([
          item.transitionKind && item.transitionKind !== ROUTE && humanise(item.transitionKind),
          item.checkpoint != null && `checkpoint ${String(item.checkpoint)}`,
        ]),
        note: item.reason ?? null,
        ...(item.transitionKind === ROUTE ? { flag: 'routed' as const } : {}),
      }
    case 'stage_entered': {
      const vetoed = (item.vetoFindings?.length ?? 0) > 0
      return {
        title: `Entered ${labels.stage(item.stageId)}`,
        facts: compact([
          ...constructFacts(item),
          item.iteration != null && `entry ${String(item.iteration)}`,
          item.checkpoint != null && `checkpoint ${String(item.checkpoint)}`,
          item.outcome && item.outcome !== ROUTE && humanise(item.outcome),
        ]),
        note: vetoed ? (item.vetoFindings ?? []).join('\n') : null,
        ...(vetoed ? { flag: 'vetoed' as const } : item.outcome === ROUTE ? { flag: 'routed' as const } : {}),
        ...((item.outcomeNotes?.length ?? 0) > 0 ? { warnings: (item.outcomeNotes ?? []).map(outcomeNoteText) } : {}),
        ...(stageErrorText(item.error) ? { stageError: stageErrorText(item.error) } : {}),
      }
    }
    case 'agent_run': {
      const tokens =
        item.inputTokens != null && item.outputTokens != null
          ? `${formatNumber(item.inputTokens)} in / ${formatNumber(item.outputTokens)} out tokens`
          : null
      return {
        title: item.turnIndex != null
          ? `${item.agentKey ?? 'Agent'} turn in ${labels.stage(item.stageId)}`
          : `${item.agentKey ?? 'Agent'} run in ${labels.stage(item.stageId)}`,
        facts: compact([
          ...constructFacts(item),
          item.agentRunStatus && agentRunStatusLabels[item.agentRunStatus],
          item.model,
          item.promptVersion && `prompt ${formatPromptVersion(item.promptVersion)}`,
          tokens,
          // FR-605: the cache split, the cached share and the cost ("Cost unknown" for an unpriced model, FR-602).
          ...(item.usage ? usageFacts(item.usage) : [item.cost != null && formatCost(item.cost)]),
          item.durationMs != null && formatDuration(item.durationMs, { hours: true }),
        ]),
        note: item.error ?? null,
        ...(splitFeedback(item.feedback) ? { feedback: splitFeedback(item.feedback) } : {}),
      }
    }
    case 'gate_created':
      return {
        title: `${labels.gate(item.gateId, item.gateType)} raised`,
        facts: compact([gateStatusText(item.gateStatus)]),
        note: null,
      }
    case 'gate_decided':
      return {
        title: `${labels.gate(item.gateId, item.gateType)} decided`,
        facts: compact([gateStatusText(item.gateStatus), item.decision && humanise(item.decision)]),
        note: item.comment ?? null,
      }
    case 'artifact_version':
      return {
        title: `${labels.artifact(item.artifactKey)} v${String(item.artifactVersion ?? '?')}`,
        facts: compact([
          ...constructFacts(item),
          item.artifactStatus && artifactStatusLabels[item.artifactStatus],
          item.contentHash?.slice(0, 12),
        ]),
        note: null,
      }
  }
}
