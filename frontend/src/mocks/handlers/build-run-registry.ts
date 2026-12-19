import type { Schemas } from '../../api/client'
import { nextId } from './auth'
import { sdlcDefinition } from './pipeline-definitions'
import { projectsDb, type StoredProject } from './projects'

type Gate = Schemas['GateDto']
type PipelineGate = Schemas['PipelineGateDto']
type PipelineRun = Schemas['PipelineRunDto']

/**
 * FR-611, FR-612: a Build project's runs as the engine routes serve them, one per release version (`subjectId`). The
 * mock keeps Build gates and agent runs in the project store (`StoredProject.gates`, `.runs`); this registry gives each
 * release version a stable run id and finds the project and version back from it.
 */
const runIdByVersion = new Map<string, string>()
const versionByRunId = new Map<string, { projectId: string; versionId: string }>()

/** The run id of a Build project's release version (created on first use). */
export function buildRunIdOf(project: StoredProject, versionId: string): string {
  const key = `${project.id}:${versionId}`
  let runId = runIdByVersion.get(key)
  if (!runId) {
    runId = nextId()
    runIdByVersion.set(key, runId)
    versionByRunId.set(runId, { projectId: project.id, versionId })
  }
  return runId
}

/** The Build project and release version of a run id, or `undefined` for any other run (an engine run). */
export function buildRunOf(runId: unknown): { project: StoredProject; versionId: string } | undefined {
  const entry = typeof runId === 'string' ? versionByRunId.get(runId) : undefined
  const project = entry ? projectsDb.projects.find((p) => p.id === entry.projectId) : undefined
  return entry && project ? { project, versionId: entry.versionId } : undefined
}

/** The stage each SDLC gate is declared on (`sdlc.pipeline.yaml`). */
const gateStage: Record<Gate['type'], string> = {
  spec_approval: 'specification',
  plan_approval: 'planning',
  pre_release: 'release',
  escalation: 'review',
}

const gateTitles: Record<Gate['type'], string> = {
  spec_approval: 'Specification approval',
  plan_approval: 'Plan approval',
  pre_release: 'Release approval',
  escalation: 'Escalation',
}

/** FR-611: a stored Build gate as the engine's gate of its version's run. */
export function toPipelineGate(project: StoredProject, gate: Gate): PipelineGate {
  const user = gate.decidedBy && !gate.decidedBy.isSystem ? gate.decidedBy : null
  return {
    id: gate.id,
    runId: buildRunIdOf(project, gate.releaseVersionId),
    projectId: project.id,
    type: gate.type,
    title: gateTitles[gate.type],
    stageId: gateStage[gate.type],
    status: gate.status,
    artifactId: gate.artifactId,
    artifactKey: gate.artifactType,
    artifactVersion: gate.artifactVersion,
    createdAt: gate.createdAt,
    decidedAt: gate.decidedAt,
    decidedByUserId: user?.id ?? null,
    comment: gate.comment,
    decision: gate.decision,
    targetCheckpoint: gate.targetCheckpoint,
    overdue: gate.overdue,
    description: null,
    decidedByActor: null,
    decidedByLabel: null,
    decidedByName: user?.name ?? null,
    remindedAt: gate.remindedAt,
    releaseVersionId: gate.releaseVersionId,
    reason: gate.reason,
    escalationReason: gate.escalationReason,
    executionStepId: gate.executionStepId,
    stepNumber: gate.stepNumber,
  }
}

/** FR-612: the Build project's runs, newest version first. */
export function buildPipelineRuns(project: StoredProject): PipelineRun[] {
  return [...project.releaseVersions]
    .sort((a, b) => b.createdAt.localeCompare(a.createdAt) || b.id.localeCompare(a.id))
    .map((v) => {
      const runs = project.runs.filter((r) => r.releaseVersionId === v.id)
      const inputTokens = runs.reduce((sum, r) => sum + r.inputTokens, 0)
      const outputTokens = runs.reduce((sum, r) => sum + r.outputTokens, 0)
      return {
        id: buildRunIdOf(project, v.id),
        projectId: project.id,
        pipelineId: sdlcDefinition.pipelineId,
        pipelineTitle: sdlcDefinition.title,
        definitionHash: sdlcDefinition.hash,
        hashShort: sdlcDefinition.hash.slice(0, 12),
        currentStage: project.currentPhase,
        currentStageTitle: null,
        packStatus: project.status,
        status: v.status === 'released' || v.status === 'imported' ? 'completed' : 'active',
        checkpoint: project.checkpoint,
        startedAt: v.createdAt,
        completedAt: v.releasedAt,
        cost: runs.reduce((sum, r) => sum + r.costEstimate, 0),
        inputTokens,
        outputTokens,
        tokens: inputTokens + outputTokens,
        agentRuns: runs.length,
        subjectId: v.id,
      }
    })
}
