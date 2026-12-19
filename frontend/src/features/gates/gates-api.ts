import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { engineKeys } from '../../engine/api/keys'
import { invalidateProject } from '../lifecycle/lifecycle-api'
import { artifactTypeLabels, escalationReasonLabels, gateTypeLabels } from '../projects/labels'
import { projectKeys, unwrap } from '../projects/projects-api'

export type GateType = Schemas['GateType']
export type GateStatus = Schemas['GateStatus']
export type EscalationDecision = NonNullable<Schemas['EscalationDecision']>
export type EscalationReason = NonNullable<Schemas['EscalationReason']>
export type DecideBuildGateRequest = Schemas['DecidePipelineGateRequest']
export type PipelineGate = Schemas['PipelineGateDto']

/**
 * A Build project gate (FR-12–FR-15) as the Build pages show it, read from the engine's gate of the project's run
 * (FR-611): the SDLC's gate and artefact keys as the lifecycle's types, the decider as an actor, and the `runId` its
 * decision is posted to.
 */
export interface Gate {
  id: string
  runId: string
  type: GateType
  status: GateStatus
  artifactId: string | null
  artifactType: Schemas['ArtifactType'] | null
  artifactVersion: number | null
  escalationReason: EscalationReason | null
  reason: string | null
  createdAt: string
  decidedAt: string | null
  decidedBy: Schemas['ActorDto'] | null
  comment: string | null
  decision: EscalationDecision | null
  targetCheckpoint: number | null
  overdue: boolean
  remindedAt: string | null
  executionStepId: string | null
  stepNumber: number | null
  releaseVersionId: string | null
}

const isGateType = (v: string): v is GateType => Object.hasOwn(gateTypeLabels, v)
const isArtifactType = (v: string | null | undefined): v is Schemas['ArtifactType'] =>
  typeof v === 'string' && Object.hasOwn(artifactTypeLabels, v)
const isEscalationReason = (v: string | null | undefined): v is EscalationReason =>
  typeof v === 'string' && Object.hasOwn(escalationReasonLabels, v)

/** Who decided: a user (by name), an app's label (FR-494), or the system (cancelled by the lifecycle); `null` while pending. */
function decider(g: PipelineGate): Schemas['ActorDto'] | null {
  if (g.decidedByUserId) {
    return { id: g.decidedByUserId, name: g.decidedByName ?? 'Deleted user', isSystem: false }
  }
  const app = g.decidedByLabel ?? g.decidedByActor
  if (app) {
    return { id: null, name: app, isSystem: false }
  }
  return null
}

/** The Build view of a run's gate, or `null` for a gate type the SDLC doesn't have (never on a Build run). */
export function toBuildGate(g: PipelineGate): Gate | null {
  if (!isGateType(g.type)) {
    return null
  }
  return {
    id: g.id,
    runId: g.runId,
    type: g.type,
    status: g.status,
    artifactId: g.artifactId,
    artifactType: isArtifactType(g.artifactKey) ? g.artifactKey : null,
    artifactVersion: g.artifactVersion,
    escalationReason: isEscalationReason(g.escalationReason) ? g.escalationReason : null,
    reason: g.reason ?? null,
    createdAt: g.createdAt,
    decidedAt: g.decidedAt,
    decidedBy: decider(g),
    comment: g.comment,
    decision: g.decision,
    targetCheckpoint: g.targetCheckpoint,
    overdue: g.overdue,
    remindedAt: g.remindedAt ?? null,
    executionStepId: g.executionStepId ?? null,
    stepNumber: g.stepNumber ?? null,
    releaseVersionId: g.releaseVersionId ?? null,
  }
}

/** The most gates one read returns (`ListProjectPipelineGates` caps `limit` at 500). */
export const PROJECT_GATES_LIMIT = 500

/**
 * FR-12–FR-15, FR-611: every gate of the project, newest first (members), in one read of the project's run gates
 * (with its gates recorded before runs); with `releaseVersionId`, only that release version's gates (FR-62), picked
 * from the same cached list.
 */
export function useGates(id: string, releaseVersionId?: string) {
  return useQuery({
    queryKey: projectKeys.gates(id),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/projects/{id}/pipeline-gates', {
          params: { path: { id }, query: { limit: PROJECT_GATES_LIMIT } },
          signal,
        }),
      ).flatMap((g) => toBuildGate(g) ?? []),
    select: releaseVersionId ? (gates: Gate[]) => gates.filter((g) => g.releaseVersionId === releaseVersionId) : undefined,
  })
}

interface DecideVariables {
  gate: Pick<Gate, 'id' | 'runId'>
  body: DecideBuildGateRequest
}

/**
 * A project gate decision also changes the Gate inbox (0.7.0 FR-307), which doesn't follow project events live, and
 * the run's own gate list (the engine views).
 */
function invalidateAfterDecision(queryClient: QueryClient, id: string, runId: string) {
  return Promise.all([
    invalidateProject(queryClient, id),
    queryClient.invalidateQueries({ queryKey: engineKeys.gateInboxAll() }),
    queryClient.invalidateQueries({ queryKey: engineKeys.run(runId) }),
  ])
}

/**
 * FR-13/FR-14, FR-611: approve a pending gate (Owner) through its run's gate route, as the gate inbox and an approval
 * link do. Escalation gates send `decision` (and `targetCheckpoint` for a rollback). Both outcomes refresh the
 * project: success applies the transition, GATE_NOT_PENDING means our list is stale.
 */
export function useApproveBuildGate(id: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ gate, body }: DecideVariables) =>
      unwrap(
        await api.POST('/api/pipeline-runs/{runId}/gates/{gateId}/approve', {
          params: { path: { runId: gate.runId, gateId: gate.id } },
          body,
        }),
      ),
    onSettled: (_data, _error, { gate }) => invalidateAfterDecision(queryClient, id, gate.runId),
  })
}

/** FR-13, FR-611: reject a pending gate (Owner); the comment is the feedback for the re-run agent. */
export function useRejectBuildGate(id: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ gate, body }: DecideVariables) =>
      unwrap(
        await api.POST('/api/pipeline-runs/{runId}/gates/{gateId}/reject', {
          params: { path: { runId: gate.runId, gateId: gate.id } },
          body,
        }),
      ),
    onSettled: (_data, _error, { gate }) => invalidateAfterDecision(queryClient, id, gate.runId),
  })
}
