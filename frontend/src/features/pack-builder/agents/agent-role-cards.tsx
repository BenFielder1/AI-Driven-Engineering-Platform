import { useScopedPipelines } from '../../../engine/api/pipeline-scope'
import { usePipelineDefinitions } from '../../../engine/api/run-control-hooks'
import { rolesFromDefinitions, withPackAgents, type AgentRole } from '../../../engine/components/agent-roles'
import { RoleCard, RoleCardGrid, RoleCardItem } from '../../../engine/components/role-card'
import { Link } from '../../../lib/navigation'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { usePackComponents, type PackAgent } from '../pack-api'

/**
 * FR-569: the pack's agents as role cards: title (a link to the editor), purpose, model and prompt version, tools as
 * chips with their tiers (from the pack's tools), and from the pipelines that compile (FR-466 drafts) the stages,
 * reads, writes, gates and handoffs. While the tools or pipelines load, or if they fail, the cards show what the agents
 * list gives; the editor still has the full detail.
 */
export function AgentRoleCards({ agents }: { agents: readonly PackAgent[] }) {
  const { project } = useEngineProject()
  const tools = usePackComponents(project.id, 'tools')
  const pipelines = useScopedPipelines()
  const definitions = usePipelineDefinitions(pipelines.data ?? [])
  const merged = withPackAgents(rolesFromDefinitions(definitions.definitions), agents, tools.data ?? [])
  // The pack's agents only, in the list's order (a definition could name an agent the pack no longer has).
  const roles = agents.map((a) => merged.find((r) => r.key === a.key)).filter((r): r is AgentRole => r !== undefined)
  return (
    <RoleCardGrid label="Agents">
      {roles.map((role) => (
        <RoleCardItem key={role.key}>
          <RoleCard
            role={role}
            title={
              <Link to={engineRoutes.agent} params={{ id: project.id, key: role.key }} className="underline-offset-4 hover:underline">
                {role.title}
              </Link>
            }
          />
        </RoleCardItem>
      ))}
    </RoleCardGrid>
  )
}
