import type { WhyCheck, WhyMadeBy } from '../../components/shared/why-panel'
import type { PipelineDefinition, PipelineRun, RunArtifact, TimelineItem } from '../api/types'
import { formatPromptVersion, humanise } from '../format'
import type { DefinitionLabels } from '../labels'

/** The `error` prefix of an attempt whose output failed the stage's checks (backend `StageValidationRules`, D-0.7.0-33). */
export const VALIDATION_REJECTED_PREFIX = 'validation_rejected: '

/** An input the artefact's stage read, at the version it read (a link is the host's). */
export interface WhyInput {
  key: string
  title: string
  version: number
}

/** FR-568 rows for an engine artefact version, as data (the panel turns inputs into links). */
export interface EngineWhy {
  madeBy?: WhyMadeBy
  inputs: WhyInput[]
  checks: WhyCheck[]
  retries?: { attempts: number; reasons: string[] }
}

export interface EngineWhySource {
  /** The version explained: its key, number, id, producing agent run and author. */
  version: { id: string; key: string; version: number; createdAt: string; agentRunId: string | null; createdBy?: { name: string } | null }
  /** The run's timeline entries, in time order (as many pages as are loaded). */
  items: readonly TimelineItem[]
  definition: PipelineDefinition | undefined
  /** The run's artefacts with their versions (newest first). */
  artifacts: readonly RunArtifact[] | undefined
  run: Pick<PipelineRun, 'pinnedArtifacts'> | undefined
  labels: DefinitionLabels
}

/** The findings of a rejected attempt, one per line (the guards' reasons, then schema errors). */
export function rejectedFindings(error: string | null | undefined): string[] | null {
  if (!error?.startsWith(VALIDATION_REJECTED_PREFIX)) {
    return null
  }
  return error
    .slice(VALIDATION_REJECTED_PREFIX.length)
    .split('\n')
    .map((l) => l.trim())
    .filter(Boolean)
}

const allStages = (definition: PipelineDefinition | undefined) =>
  definition?.stages.flatMap((s) => [s, ...(s.branches ?? []).flatMap((b) => b.stages)]) ?? []

/**
 * FR-568 for an engine artefact version, from what the API records:
 * - **Made by:** the producing agent run's timeline entry (agent role, model, prompt version; the engine timeline has no
 *   provider), else the person who added it, else the pack's code in its stage.
 * - **Inputs used:** the stage's declared inputs (definition), each at the version pinned for the run (project scope) or
 *   the newest version that existed when this one was made.
 * - **Checks:** each earlier attempt the stage's checks rejected, with its findings, then "passed" on the attempt that
 *   stood; and the stage entry's veto findings.
 * - **Retries:** the agent's attempts in that stage entry, with why each earlier one didn't stand.
 * Assumptions aren't recorded by the engine, so there is no such row.
 */
export function engineArtifactWhy({ version, items, definition, artifacts, run, labels }: EngineWhySource): EngineWhy {
  const produced = items.find((i) => i.kind === 'artifact_version' && (i.artifactId === version.id || (i.artifactKey === version.key && i.artifactVersion === version.version)))
  const agentRunId = version.agentRunId ?? produced?.agentRunId ?? null
  const producing = agentRunId ? items.find((i) => i.kind === 'agent_run' && i.agentRunId === agentRunId) : undefined
  const stageId = producing?.stageId ?? produced?.stageId ?? allStages(definition).find((s) => s.output === version.key)?.id ?? null
  const stage = allStages(definition).find((s) => s.id === stageId)

  let madeBy: WhyMadeBy | undefined
  if (producing) {
    madeBy = {
      kind: 'agent',
      role: humanise(producing.agentKey ?? 'agent'),
      model: producing.model ?? null,
      promptVersion: producing.promptVersion ? formatPromptVersion(producing.promptVersion) : null,
    }
  } else if (version.createdBy) {
    madeBy = { kind: 'person', name: version.createdBy.name }
  } else if (stage?.kind === 'code') {
    madeBy = { kind: 'code', stage: `“${stage.title}”` }
  }

  const madeAt = producing?.at ?? version.createdAt
  const inputs: WhyInput[] = []
  for (const key of stage?.inputs ?? []) {
    const pinned = run?.pinnedArtifacts?.find((p) => p.key === key)?.version
    const newest = artifacts?.find((a) => a.key === key)?.versions.find((v) => v.createdAt <= madeAt)?.version
    const at = pinned ?? newest
    if (at !== undefined) {
      inputs.push({ key, title: labels.artifact(key), version: at })
    }
  }

  // The attempts: the agent's runs in this stage since the stage entry the producing run belongs to.
  const attempts: TimelineItem[] = []
  const checks: WhyCheck[] = []
  if (producing && stageId) {
    const index = items.indexOf(producing)
    let start = 0
    for (let i = index; i >= 0; i--) {
      const item = items[i]
      if (item?.kind === 'stage_entered' && item.stageId === stageId) {
        start = i
        const vetoes = item.vetoFindings ?? []
        if (vetoes.length > 0) {
          checks.push({ id: `veto-${item.id}`, name: `Rules on entering “${labels.stage(stageId)}”`, result: 'failed', findings: vetoes })
        }
        break
      }
    }
    for (let i = start; i <= index; i++) {
      const item = items[i]
      if (item?.kind === 'agent_run' && item.stageId === stageId && item.agentKey === producing.agentKey && item.turnIndex == null) {
        attempts.push(item)
      }
    }
  }

  const reasons: string[] = []
  attempts.forEach((attempt, i) => {
    const findings = rejectedFindings(attempt.error)
    const n = String(i + 1)
    if (findings) {
      checks.push({ id: `attempt-${attempt.id}`, name: `Output checks, attempt ${n}`, result: 'failed', findings })
      if (attempt !== producing) {
        reasons.push(`Attempt ${n} failed the stage’s checks.`)
      }
    } else if (attempt !== producing) {
      reasons.push(attempt.error ? `Attempt ${n}: ${attempt.error}` : `Attempt ${n} was run again.`)
    }
  })
  if (producing && checks.some((c) => c.id.startsWith('attempt-')) && !rejectedFindings(producing.error)) {
    checks.push({ id: `attempt-${producing.id}`, name: `Output checks, attempt ${String(attempts.length)}`, result: 'passed', findings: [] })
  }

  return {
    ...(madeBy ? { madeBy } : {}),
    inputs,
    checks,
    ...(attempts.length > 1 ? { retries: { attempts: attempts.length, reasons } } : {}),
  }
}
