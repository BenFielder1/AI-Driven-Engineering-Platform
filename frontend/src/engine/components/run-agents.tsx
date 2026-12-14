import { useRunTimeline } from '../api/hooks'
import type { PipelineDefinition, RunGate, RunStage } from '../api/types'
import { agentRoleStatus, rolesFromDefinitions, withRunAgents } from './agent-roles'
import { RoleCard, RoleCardGrid, RoleCardItem } from './role-card'

/**
 * FR-569 on a run page: a role card per agent the run's pinned definition runs, with the model and prompt version
 * from the loaded timeline entries. The agent of an active stage is marked "Working"; one whose stage waits at a gate
 * "Waiting for you" (the viewer may decide it) or "Waiting for approval". The definition carries no tools or purpose,
 * so those rows show only for what the timeline records (D-1.0.0-89).
 */
export function RunAgents({
  runId,
  definition,
  stages,
  gates,
  canAct,
}: {
  runId: string
  definition: PipelineDefinition | undefined
  stages: readonly RunStage[] | undefined
  gates: readonly RunGate[] | undefined
  canAct: (gate: RunGate) => boolean
}) {
  // The timeline's own paged query (shared cache): only the entries already loaded, never more pages.
  const timeline = useRunTimeline(runId)
  if (!definition) {
    return <p className="text-sm text-muted-foreground">The agents show once the pipeline definition loads.</p>
  }
  const items = timeline.data?.pages.flatMap((p) => p.items) ?? []
  const roles = withRunAgents(rolesFromDefinitions([definition]), items)
  if (roles.length === 0) {
    return <p className="text-sm text-muted-foreground">This pipeline runs no agents.</p>
  }
  return (
    <RoleCardGrid label="Agents in this run">
      {roles.map((role) => (
        <RoleCardItem key={role.key}>
          <RoleCard role={role} headingLevel={4} status={agentRoleStatus(role, stages ?? [], gates ?? [], canAct)} />
        </RoleCardItem>
      ))}
    </RoleCardGrid>
  )
}
