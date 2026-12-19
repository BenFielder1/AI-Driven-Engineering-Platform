import { engineRoutes } from '../../engine-projects/project/engine-project-access'
import { ComponentList } from '../component-list'
import { ComponentEditorPage } from '../editor-kit'
import { packFileTypes } from '../import-dialog'
import { AgentEditor } from './agent-editor'
import { AgentRoleCards } from './agent-role-cards'

const upload = {
  label: 'Upload an agent',
  accept: packFileTypes.agent,
  description: 'An agents/<key>.md file: front matter (title, description, model, tools) between --- lines, then the prompt. An agent with the same key is replaced after you confirm.',
}

/** /engine/:id/agents (FR-453): the pack's agents as role cards (FR-569), New (`?new=1`) and Upload. */
export function AgentsPage() {
  return (
    <ComponentList
      kind="agents"
      title="Agents"
      noun="agent"
      listTo={engineRoutes.agents}
      itemTo={engineRoutes.agent}
      emptyDescription="An agent is a prompt a pipeline stage runs. Create one, or upload an agent file."
      upload={upload}
      meta={(agent) => `prompt version ${String(agent.promptVersion)}${agent.llm ? ` · ${agent.llm.model}` : agent.model ? ` · ${agent.model}` : ''}`}
      renderItems={(agents) => <AgentRoleCards agents={agents} />}
      renderCreate={() => <AgentEditor item={undefined} editable onReload={() => Promise.resolve()} reloading={false} />}
    />
  )
}

/** /engine/:id/agents/:key (FR-453): one agent's editor. */
export function AgentPage({ componentKey }: { componentKey: string }) {
  return (
    <ComponentEditorPage
      kind="agents"
      componentKey={componentKey}
      noun="agent"
      listTo={engineRoutes.agents}
      render={(props) => <AgentEditor {...props} />}
    />
  )
}
