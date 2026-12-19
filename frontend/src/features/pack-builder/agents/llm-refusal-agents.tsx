import { useMemo, type ReactNode } from 'react'

import { LlmRefusalAgentsContext } from '../../../components/shared/llm-refusal'
import { isUserPack, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { canEditPack } from '../builder-common'
import { usePackComponents } from '../pack-api'

/**
 * FR-610: tells the engine project's LLM refusals which agents to link to their editor: those with their own LLM
 * choice (or a kept pre-1.1.0 model) in the project's own pack, when the user can edit it. Official packs and readers
 * load nothing, so every agent is fixed in Settings → LLM.
 */
export function LlmRefusalAgentsProvider({ children }: { children: ReactNode }) {
  const { project, access } = useEngineProject()
  const enabled = isUserPack(project) && canEditPack(access)
  const agents = usePackComponents(project.id, 'agents', { enabled })
  const data = enabled ? agents.data : undefined
  const value = useMemo(
    () => ({ projectId: project.id, editable: new Set((data ?? []).filter((a) => a.llm != null || a.model != null).map((a) => a.key)) }),
    [project.id, data],
  )
  return <LlmRefusalAgentsContext value={value}>{children}</LlmRefusalAgentsContext>
}
